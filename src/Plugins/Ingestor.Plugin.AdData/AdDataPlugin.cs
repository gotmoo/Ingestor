using System.Data;
using System.DirectoryServices.Protocols;
using System.Globalization;
using System.Net;
using System.Security.Principal;
using System.Text.Json.Nodes;
using Ingestor.Abstractions.Attributes;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;
using Ingestor.Core.DataSources;
using Ingestor.Plugin.AdData.Models;

namespace Ingestor.Plugin.AdData;

[DataSourcePlugin("AdData")]
public class AdDataPlugin : BaseDataSource
{
    private static readonly Dictionary<string, string> SearchFilters = new();
    public override string Name => "AdData";

    public override PluginManifest Manifest => new()
    {
        Name = "AdData",
        Product = "ActiveDirectory",
        Frequency = "Daily",
        Description = "Collects user detail data from the configured domains."
    };

    public AdDataPlugin(IIngestionLogger logger, ApiConfig apiConfig) : base(logger, apiConfig)
    {
    }

    public override Task<PluginPreparationResult> PrepareAsync(
        DataSourceConfig config,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var result = new PluginPreparationResult();

        try
        {
            var options = AdPluginOptions.FromConfig(config);
            ConfigValidation.ValidateConfiguration(Name, options);

            foreach (var domain in options.Domains)
            {
                if (!string.Equals(domain.Authentication, "ExplicitUser", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (domain.SecretReferences.TryGetValue("UserName", out var userNameReference))
                {
                    result.RequiredSecrets.Add(new RuntimeSecretRequirement
                    {
                        RuntimeKey = BuildRuntimeSecretKey(domain.Domain, "UserName"),
                        Required = true,
                        Description = $"LDAP bind username for domain '{domain.Domain}'.",
                        Reference = userNameReference
                    });
                }

                if (domain.SecretReferences.TryGetValue("UserPassword", out var userPasswordReference))
                {
                    result.RequiredSecrets.Add(new RuntimeSecretRequirement
                    {
                        RuntimeKey = BuildRuntimeSecretKey(domain.Domain, "UserPassword"),
                        Required = true,
                        Description = $"LDAP bind password for domain '{domain.Domain}'.",
                        Reference = userPasswordReference
                    });
                }
            }

            result.Messages.Add(new PluginValidationMessage
            {
                Severity = PluginValidationSeverity.Info,
                Code = "CONFIG_VALID",
                Message = $"{Name}: Configuration prepared successfully."
            });
        }
        catch (Exception ex)
        {
            result.Messages.Add(new PluginValidationMessage
            {
                Severity = PluginValidationSeverity.Error,
                Code = "CONFIG_VALIDATION_FAILED",
                Message = ex.Message,
                Path = "PluginConfiguration"
            });
        }

        return Task.FromResult(result);
    }

    private string BuildRuntimeSecretKey(string domain, string secretName)
    {
        return $"{Name}:Domains:{domain}:{secretName}";
    }

    public override async Task ExecuteAsync(
        DataSourceConfig config,
        IDataPipelineSink sink,
        CancellationToken cancellationToken = default)
    {
        //TODO: Validate configuration, stop on error


        var options = AdPluginOptions.FromConfig(config);
        ConfigValidation.ValidateConfiguration(Name, options);

        if (options.Domains.Count == 0)
        {
            Logger.LogStatus($"{Name}: No domains configured. Nothing to do.", 1);
            return;
        }

        Logger.LogStatus($"{Name}: Starting Active Directory collection for {options.Domains.Count} domain(s).", 1);

        await TruncateStagingTablesAsync(config, options, sink, cancellationToken);

        var domainTasks = options.Domains
            .Select(domain => CollectDomainAsync(config, options, domain, sink, cancellationToken))
            .ToArray();

        var domainResults = await Task.WhenAll(domainTasks);

        foreach (var domainResult in domainResults.OrderBy(x => x.Domain, StringComparer.OrdinalIgnoreCase))
        {
            var status = domainResult.Succeeded ? "Succeeded" : "Failed";
            Logger.LogStatus(
                $"{Name}: Domain '{domainResult.Domain}' completed with status '{status}'. " +
                $"Collectors attempted: {domainResult.CollectorsAttempted}, succeeded: {domainResult.CollectorsSucceeded}, failed: {domainResult.CollectorsFailed}.",
                1);

            if (!domainResult.Succeeded && domainResult.Exception is not null)
            {
                Logger.LogError($"{Name}: Domain '{domainResult.Domain}' failed.", domainResult.Exception);
            }
        }

        await MergeCollectorsAsync(config, options, domainResults, sink, cancellationToken);
    }

    private async Task<DomainExecutionResult> CollectDomainAsync(
        DataSourceConfig config,
        AdPluginOptions options,
        AdDomainConfig domain,
        IDataPipelineSink sink,
        CancellationToken cancellationToken)
    {
        Logger.LogStatus($"{Name}: Starting domain '{domain.Domain}'.", 1);

        var collectorResults = new List<CollectorExecutionResult>();

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var userResult = await CollectUsersForDomainAsync(config, options, domain, sink, cancellationToken);
            collectorResults.Add(userResult);

            cancellationToken.ThrowIfCancellationRequested();

            var computerResult = await CollectComputersForDomainAsync(config, options, domain, sink, cancellationToken);
            collectorResults.Add(computerResult);

            var succeeded = collectorResults.All(x => x.Succeeded);

            return new DomainExecutionResult(
                Domain: domain.Domain,
                IsRequired: domain.IsRequired,
                Succeeded: succeeded,
                CollectorsAttempted: collectorResults.Count,
                CollectorsSucceeded: collectorResults.Count(x => x.Succeeded),
                CollectorsFailed: collectorResults.Count(x => !x.Succeeded),
                CollectorResults: collectorResults,
                Exception: collectorResults.FirstOrDefault(x => !x.Succeeded)?.Exception);
        }
        catch (Exception ex)
        {
            return new DomainExecutionResult(
                Domain: domain.Domain,
                IsRequired: domain.IsRequired,
                Succeeded: false,
                CollectorsAttempted: collectorResults.Count,
                CollectorsSucceeded: collectorResults.Count(x => x.Succeeded),
                CollectorsFailed: collectorResults.Count(x => !x.Succeeded),
                CollectorResults: collectorResults,
                Exception: ex);
        }
    }

    private async Task TruncateStagingTablesAsync(
        DataSourceConfig config,
        AdPluginOptions options,
        IDataPipelineSink sink,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Logger.LogStatus($"{Name}: Preparing staging tables before domain collection begins.", 1);

        if (options.AdUser is not null && options.AdUser.TruncateStaging)
        {
            await PrepareCollectorStagingAsync(
                config,
                collectorName: "AdUser",
                collector: options.AdUser,
                cancellationToken: cancellationToken,
                sink: sink);
        }

        if (options.AdComputer is not null && options.AdComputer.TruncateStaging)
        {
            await PrepareCollectorStagingAsync(
                config,
                collectorName: "AdComputer",
                collector: options.AdComputer,
                cancellationToken: cancellationToken,
                sink: sink);
        }
    }

    private async Task PrepareCollectorStagingAsync(
        DataSourceConfig config,
        string collectorName,
        AdCollectorConfig collector,
        IDataPipelineSink sink,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Logger.LogStatus(
            $"{Name}: Truncating staging table '{collector.StagingTable}' for collector '{collectorName}'.",
            1);

        var data = CreateStagingPreparationTable(collectorName);
        var batch = CreateBatch(
            config,
            datasetName: $"{collectorName}_StagingPreparation",
            data: data,
            isFirstChunk: true,
            isLastChunk: false,
            collectedAtUtc: DateTime.UtcNow);

        batch.IngestionTable = string.Empty;
        batch.StagingTable = collector.StagingTable;
        batch.FinalTable = collector.FinalTable;
        batch.MergeStoredProcedure = null;
        batch.TruncateIngestion = false;
        batch.TruncateStaging = true;
        batch.RecreateIngestionTable = false;

        await sink.ProcessAsync(batch, cancellationToken);
    }

    private static DataTable CreateStagingPreparationTable(string tableName)
    {
        return new DataTable(tableName);
    }

    private Task<CollectorExecutionResult> CollectUsersForDomainAsync(
        DataSourceConfig config,
        AdPluginOptions options,
        AdDomainConfig domain,
        IDataPipelineSink sink,
        CancellationToken cancellationToken)
    {
        var collector = new AdUserDomainCollector(this, Logger);
        return collector.CollectAsync(config, options, domain, sink, cancellationToken);
    }

    private Task<CollectorExecutionResult> CollectComputersForDomainAsync(
        DataSourceConfig config,
        AdPluginOptions options,
        AdDomainConfig domain,
        IDataPipelineSink sink,
        CancellationToken cancellationToken)
    {
        var collector = new AdComputerDomainCollector(this, Logger);
        return collector.CollectAsync(config, options, domain, sink, cancellationToken);
    }

    private async Task MergeCollectorsAsync(
        DataSourceConfig config,
        AdPluginOptions options,
        IReadOnlyCollection<DomainExecutionResult> domainResults,
        IDataPipelineSink sink,
        CancellationToken cancellationToken)
    {
        await MergeCollectorIfEligibleAsync(
            config,
            collectorName: "AdUser",
            collector: options.AdUser,
            domainResults: domainResults,
            sink: sink,
            cancellationToken: cancellationToken);

        await MergeCollectorIfEligibleAsync(
            config,
            collectorName: "AdComputer",
            collector: options.AdComputer,
            domainResults: domainResults,
            sink: sink,
            cancellationToken: cancellationToken);
    }

    private async Task MergeCollectorIfEligibleAsync(
        DataSourceConfig config,
        string collectorName,
        AdCollectorConfig? collector,
        IReadOnlyCollection<DomainExecutionResult> domainResults,
        IDataPipelineSink sink,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (collector is null)
        {
            Logger.LogStatus($"{Name}: Collector '{collectorName}' is not configured. Merge skipped.", 1);
            return;
        }

        var participatingResults = domainResults
            .Where(result => collector.IncludesDomain(result.Domain))
            .ToArray();

        if (participatingResults.Length == 0)
        {
            Logger.LogStatus($"{Name}: Collector '{collectorName}' has no participating domains. Merge skipped.", 1);
            return;
        }

        var failedRequiredDomains = participatingResults
            .Where(result => result.IsRequired && !result.Succeeded)
            .Select(result => result.Domain)
            .OrderBy(domain => domain, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (failedRequiredDomains.Length > 0)
        {
            Logger.LogStatus(
                $"{Name}: Merge skipped for collector '{collectorName}' because required domain(s) failed: {string.Join(", ", failedRequiredDomains)}.",
                1);
            return;
        }

        Logger.LogStatus(
            $"{Name}: All required domains succeeded for collector '{collectorName}'. Executing merge procedure '{collector.MergeProcedure}'.",
            1);

        var mergeBatch = CreateBatch(
            config,
            datasetName: $"{collectorName}_Merge",
            data: CreateCollectorMaintenanceTable(collectorName),
            isFirstChunk: false,
            isLastChunk: true,
            collectedAtUtc: DateTime.UtcNow);

        mergeBatch.IngestionTable = string.Empty;
        mergeBatch.StagingTable = collector.StagingTable;
        mergeBatch.FinalTable = collector.FinalTable;
        mergeBatch.MergeStoredProcedure = collector.MergeProcedure;
        mergeBatch.TruncateIngestion = false;
        mergeBatch.TruncateStaging = false;
        mergeBatch.RecreateIngestionTable = false;

        await sink.ProcessAsync(mergeBatch, cancellationToken);
    }

    private static DataTable CreateCollectorMaintenanceTable(string tableName)
    {
        return new DataTable(tableName);
    }

    internal LdapConnection CreateConnection(AdDomainConfig domain, DataSourceConfig config)
    {
        var identifier = new LdapDirectoryIdentifier(
            domain.DnsName,
            domain.Port ?? (domain.UseSsl ? 636 : 389),
            fullyQualifiedDnsHostName: true,
            connectionless: false);

        NetworkCredential credential;
        AuthType authType;

        if (string.IsNullOrWhiteSpace(domain.Username))
        {
            credential = CredentialCache.DefaultNetworkCredentials;
            authType = AuthType.Negotiate;
        }
        else
        {
            var userName = config.RuntimeSecrets[$"{Name}:Domains:{domain.Domain}:UserName"];
            var userPassword = config.RuntimeSecrets[$"{Name}:Domains:{domain.Domain}:UserPassword"];
            
            credential = new NetworkCredential(userName, userPassword ?? string.Empty);
            authType = AuthType.Negotiate;
        }

        var connection = new LdapConnection(identifier, credential, authType);
        connection.SessionOptions.ProtocolVersion = 3;
        connection.SessionOptions.ReferralChasing = ReferralChasingOptions.All;

        if (domain.UseSsl)
        {
            connection.SessionOptions.SecureSocketLayer = true;
        }

        connection.Bind();
        return connection;
    }

    internal static string DiscoverDefaultNamingContext(LdapConnection connection)
    {
        var request = new SearchRequest(
            null,
            "(objectClass=*)",
            SearchScope.Base,
            "defaultNamingContext");

        var response = (SearchResponse)connection.SendRequest(request);

        if (response.Entries.Count == 0 ||
            !response.Entries[0].Attributes.Contains("defaultNamingContext") ||
            response.Entries[0].Attributes["defaultNamingContext"].Count == 0)
        {
            throw new InvalidOperationException("Unable to discover defaultNamingContext from RootDSE.");
        }

        return response.Entries[0].Attributes["defaultNamingContext"][0]?.ToString()
               ?? throw new InvalidOperationException("RootDSE defaultNamingContext was empty.");
    }


    internal DatasetBatch CreateAdBatch(
        DataSourceConfig config,
        AdDomainConfig domain,
        DataTable data,
        DateTime collectedAtUtc,
        bool isFirstChunk,
        bool isLastChunk,
        bool enableMerge)
    {
        var batch = CreateBatch(
            config,
            datasetName: $"AdUser_{domain.Domain}",
            data: data,
            isFirstChunk: isFirstChunk,
            isLastChunk: isLastChunk,
            collectedAtUtc: collectedAtUtc);

        batch.IngestionTable = string.IsNullOrWhiteSpace(domain.IngestionTableName)
            ? config.Sql.IngestionTable
            : domain.IngestionTableName;

        if (!enableMerge)
        {
            batch.MergeStoredProcedure = null;
        }

        if (!isFirstChunk)
        {
            batch.TruncateIngestion = false;
            batch.TruncateStaging = false;
            batch.RecreateIngestionTable = false;
        }

        return batch;
    }

    internal static Type ResolveColumnType(string? typeName)
    {
        return (typeName ?? "string").Trim().ToLowerInvariant() switch
        {
            "string" => typeof(string),
            "datetime" => typeof(DateTime),
            "datetimeoffset" => typeof(DateTimeOffset),
            "bool" or "boolean" => typeof(bool),
            "int16" or "short" => typeof(short),
            "int32" or "int" => typeof(int),
            "int64" or "long" => typeof(long),
            "guid" => typeof(Guid),
            "double" => typeof(double),
            "decimal" => typeof(decimal),
            _ => typeof(string)
        };
    }

    internal static object ReadAttributeValue(SearchResultEntry entry, string attributeName, string? configuredTypeName)
    {
        if (!entry.Attributes.Contains(attributeName) || entry.Attributes[attributeName].Count == 0)
            return DBNull.Value;

        if (attributeName.Equals("objectSid", StringComparison.OrdinalIgnoreCase))
        {
            var sid = GetSid(entry);
            return sid ?? (object)DBNull.Value;
        }

        var rawValue = entry.Attributes[attributeName][0];
        var typeName = (configuredTypeName ?? "string").Trim().ToLowerInvariant();

        return typeName switch
        {
            "datetime" => ConvertToDateTime(attributeName, rawValue),
            "datetimeoffset" => ConvertToDateTimeOffset(attributeName, rawValue),
            "bool" or "boolean" => ConvertToBoolean(rawValue),
            "int16" or "short" => ConvertToInt16(rawValue),
            "int32" or "int" => ConvertToInt32(rawValue),
            "int64" or "long" => ConvertToInt64(attributeName, rawValue),
            "guid" => ConvertToGuid(rawValue),
            "double" => ConvertToDouble(rawValue),
            "decimal" => ConvertToDecimal(rawValue),
            _ => ConvertToStringValue(rawValue)
        };
    }

    internal static object ConvertToStringValue(object? rawValue)
    {
        return rawValue switch
        {
            null => DBNull.Value,
            byte[] bytes => Convert.ToHexString(bytes),
            _ => rawValue.ToString() is { Length: > 0 } text ? text : DBNull.Value
        };
    }

    internal static object ConvertToDateTime(string attributeName, object? rawValue)
    {
        if (rawValue is null)
            return DBNull.Value;

        if (attributeName.Equals("lastLogonTimestamp", StringComparison.OrdinalIgnoreCase) ||
            attributeName.Equals("pwdLastSet", StringComparison.OrdinalIgnoreCase) ||
            attributeName.Equals("lastLogon", StringComparison.OrdinalIgnoreCase) ||
            attributeName.Equals("lastLogoff", StringComparison.OrdinalIgnoreCase) ||
            attributeName.Equals("badPasswordTime", StringComparison.OrdinalIgnoreCase))
        {
            var fileTime = ParseInt64(rawValue);
            if (fileTime is null || fileTime <= 0)
                return DBNull.Value;

            try
            {
                return DateTime.FromFileTimeUtc(fileTime.Value);
            }
            catch
            {
                return DBNull.Value;
            }
        }

        if (rawValue is DateTime dateTime)
            return dateTime;

        var text = rawValue.ToString();
        if (string.IsNullOrWhiteSpace(text))
            return DBNull.Value;

        if (DateTime.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            return parsed;
        }

        return DBNull.Value;
    }

    internal static object ConvertToDateTimeOffset(string attributeName, object? rawValue)
    {
        var dateTime = ConvertToDateTime(attributeName, rawValue);
        return dateTime is DateTime parsed
            ? new DateTimeOffset(DateTime.SpecifyKind(parsed, DateTimeKind.Utc))
            : DBNull.Value;
    }

    internal static object ConvertToBoolean(object? rawValue)
    {
        if (rawValue is null)
            return DBNull.Value;

        if (rawValue is bool boolean)
            return boolean;

        var text = rawValue.ToString();
        if (bool.TryParse(text, out var parsedBool))
            return parsedBool;

        if (int.TryParse(text, out var parsedInt))
            return parsedInt != 0;

        return DBNull.Value;
    }

    internal static object ConvertToInt16(object? rawValue)
    {
        var value = ParseInt64(rawValue);
        return value is null || value < short.MinValue || value > short.MaxValue
            ? DBNull.Value
            : (short)value.Value;
    }

    internal static object ConvertToInt32(object? rawValue)
    {
        var value = ParseInt64(rawValue);
        return value is null || value < int.MinValue || value > int.MaxValue
            ? DBNull.Value
            : (int)value.Value;
    }

    internal static object ConvertToInt64(string attributeName, object? rawValue)
    {
        if (attributeName.Equals("objectSid", StringComparison.OrdinalIgnoreCase))
            return DBNull.Value;

        var value = ParseInt64(rawValue);
        return value ?? (object)DBNull.Value;
    }

    internal static object ConvertToGuid(object? rawValue)
    {
        if (rawValue is Guid guid)
            return guid;

        if (rawValue is byte[] bytes && bytes.Length == 16)
            return new Guid(bytes);

        var text = rawValue?.ToString();
        return Guid.TryParse(text, out var parsed)
            ? parsed
            : DBNull.Value;
    }

    internal static object ConvertToDouble(object? rawValue)
    {
        if (rawValue is null)
            return DBNull.Value;

        var text = rawValue.ToString();
        return double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : DBNull.Value;
    }

    internal static object ConvertToDecimal(object? rawValue)
    {
        if (rawValue is null)
            return DBNull.Value;

        var text = rawValue.ToString();
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : DBNull.Value;
    }

    internal static long? ParseInt64(object? rawValue)
    {
        if (rawValue is null)
            return null;

        return rawValue switch
        {
            long longValue => longValue,
            int intValue => intValue,
            short shortValue => shortValue,
            byte byteValue => byteValue,
            _ => long.TryParse(rawValue.ToString(), out var parsed) ? parsed : null
        };
    }

    internal static string? GetSid(SearchResultEntry entry)
    {
        if (!entry.Attributes.Contains("objectSid") || entry.Attributes["objectSid"].Count == 0)
            return null;

        var bytes = entry.Attributes["objectSid"][0] as byte[];
        return bytes is null ? null : new SecurityIdentifier(bytes, 0).Value;
    }
}