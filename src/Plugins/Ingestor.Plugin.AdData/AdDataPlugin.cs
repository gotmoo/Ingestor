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

    public override async Task ExecuteAsync(
        DataSourceConfig config,
        IDataPipelineSink sink,
        CancellationToken cancellationToken = default)
    {
        //TODO: Validate configuration, stop on error


        var options = AdPluginOptions.FromConfig(config);
        if (options.Domains.Count == 0)
        {
            Logger.LogStatus($"{Name}: No domains configured. Nothing to do.", 1);
            return;
        }

        Logger.LogStatus($"{Name}: Starting Active Directory collection for {options.Domains.Count} domain(s).", 1);

        await TruncateStagingTablesAsync(config, options, cancellationToken);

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

        var failedCriticalDomains = domainResults
            .Where(x => x.IsRequired && !x.Succeeded)
            .Select(x => x.Domain)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (failedCriticalDomains.Length > 0)
        {
            Logger.LogStatus(
                $"{Name}: Merge will be skipped because required domain(s) failed: {string.Join(", ", failedCriticalDomains)}.",
                1);

            return;
        }

        Logger.LogStatus($"{Name}: All required domains succeeded. Merge processing may continue.", 1);

        // TODO: Execute collector-specific merge flow here once collector implementations are wired up.
        // Example:
        //   - merge AdUser if all required AdUser domains succeeded
        //   - merge AdComputer if all required AdComputer domains succeeded

        //TODO: refactor data collection per domain 
        //await CollectUsersAsync(config, options, sink, cancellationToken);

        //TODO: Add Computer collector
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

    private Task TruncateStagingTablesAsync(
        DataSourceConfig config,
        AdPluginOptions options,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Logger.LogStatus($"{Name}: Preparing staging tables before domain collection begins.", 1);

        // TODO: Move collector-level staging truncation here.
        // This should happen once per collector before any domain work starts:
        //   - AdUser staging table
        //   - AdComputer staging table
        // The actual implementation will depend on how the sink / SQL execution path is exposed.

        return Task.CompletedTask;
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
        cancellationToken.ThrowIfCancellationRequested();

        Logger.LogStatus($"{Name}: AdComputer collector not yet implemented for domain '{domain.Domain}'.", 1);

        return Task.FromResult(CollectorExecutionResult.CreateSkipped("AdComputer"));
    }


    internal LdapConnection CreateConnection(AdDomainConfig domain)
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
            credential = new NetworkCredential(domain.Username, domain.Password ?? string.Empty);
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