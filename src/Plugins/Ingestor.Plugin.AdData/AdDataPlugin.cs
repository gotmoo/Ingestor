using System.Data;
using System.DirectoryServices.ActiveDirectory;
using System.Net;
using System.DirectoryServices.Protocols;
using System.Globalization;
using System.Security.Principal;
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

    internal ResilientAdClient CreateClient(AdDomainConfig domain, DataSourceConfig config)
    {
        NetworkCredential? credential;
        AuthType authType;

        switch (domain.Authentication.Trim())
        {
            case "DefaultCredentials":
                credential = CredentialCache.DefaultNetworkCredentials;
                authType = AuthType.Negotiate;
                break;

            case "ExplicitUser":
            {
                var userName = config.RuntimeSecrets[$"{Name}:Domains:{domain.Domain}:UserName"];
                var userPassword = config.RuntimeSecrets[$"{Name}:Domains:{domain.Domain}:UserPassword"];
                credential = new NetworkCredential(userName, userPassword ?? string.Empty);
                authType = AuthType.Negotiate;
                break;
            }

            case "Anonymous":
                credential = null;
                authType = AuthType.Anonymous;
                break;

            default:
                throw new InvalidOperationException(
                    $"{Name}: Unsupported authentication mode '{domain.Authentication}' for domain '{domain.Domain}'.");
        }

        return new ResilientAdClient(
            server: domain.DnsName,
            port: domain.LdapPort,
            useSsl: domain.UseSsl,
            ignoreCertificateValidationErrors: domain.IgnoreCertificateValidationErrors,
            credential: credential,
            authType: authType);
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
        var options = AdPluginOptions.FromConfig(config);
        ConfigValidation.ValidateConfiguration(Name, options);

        if (sink is not IDataPipelineOperations pipelineOperations)
        {
            throw new InvalidOperationException(
                $"{Name}: The configured pipeline sink does not support staging and merge operations.");
        }

        if (options.Domains.Count == 0)
        {
            Logger.LogStatus($"{Name}: No domains configured. Nothing to do.", 1);
            return;
        }

        Logger.LogStatus($"{Name}: Starting Active Directory collection for {options.Domains.Count} domain(s).", 1);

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

        await ExecuteCollectorPipelineAsync(
            collectorName: "AdUser",
            collector: options.AdUser,
            domainResults: domainResults,
            pipelineOperations: pipelineOperations,
            cancellationToken: cancellationToken);

        await ExecuteCollectorPipelineAsync(
            collectorName: "AdComputer",
            collector: options.AdComputer,
            domainResults: domainResults,
            pipelineOperations: pipelineOperations,
            cancellationToken: cancellationToken);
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

    private async Task ExecuteCollectorPipelineAsync(
        string collectorName,
        AdCollectorConfig? collector,
        IReadOnlyCollection<DomainExecutionResult> domainResults,
        IDataPipelineOperations pipelineOperations,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (collector is null)
        {
            Logger.LogStatus($"{Name}: Collector '{collectorName}' is not configured. Pipeline skipped.", 1);
            return;
        }

        var participatingResults = domainResults
            .Where(result => collector.IncludesDomain(result.Domain))
            .ToArray();

        if (participatingResults.Length == 0)
        {
            Logger.LogStatus($"{Name}: Collector '{collectorName}' has no participating domains. Pipeline skipped.", 1);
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
                $"{Name}: Pipeline skipped for collector '{collectorName}' because required domain(s) failed: {string.Join(", ", failedRequiredDomains)}.",
                1);
            return;
        }

        var successfulResults = participatingResults
            .Where(result => result.Succeeded)
            .OrderBy(result => result.Domain, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (successfulResults.Length == 0)
        {
            Logger.LogStatus(
                $"{Name}: Collector '{collectorName}' has no successful participating domains. Pipeline skipped.",
                1);
            return;
        }

        if (collector.TruncateStaging)
        {
            await pipelineOperations.TruncateStagingAsync(
                new StagingTruncationRequest
                {
                    PluginName = Name,
                    DatasetName = collectorName,
                    StagingTable = collector.StagingTable
                },
                cancellationToken);
        }

        var projections = BuildProjectionMap(collector);

        foreach (var result in successfulResults)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var ingestionTable = collector.DomainIngestionTable[result.Domain];

            Logger.LogStatus(
                $"{Name}: Projecting ingestion table '{ingestionTable}' into staging table '{collector.StagingTable}' for collector '{collectorName}'.",
                1);

            await pipelineOperations.ProjectToStagingAsync(
                new PipelineProjectionRequest
                {
                    PluginName = Name,
                    DatasetName = $"{collectorName}_{result.Domain}",
                    IngestionTable = ingestionTable,
                    StagingTable = collector.StagingTable,
                    Projections = projections
                },
                cancellationToken);
        }

        Logger.LogStatus(
            $"{Name}: Executing merge procedure '{collector.MergeProcedure}' for collector '{collectorName}'.",
            1);

        await pipelineOperations.MergeAsync(
            new PipelineMergeRequest
            {
                PluginName = Name,
                DatasetName = collectorName,
                StagingTable = collector.StagingTable,
                FinalTable = collector.FinalTable,
                MergeStoredProcedure = collector.MergeProcedure
            },
            cancellationToken);
    }

    private static Dictionary<string, List<StagingProjectionConfig>> BuildProjectionMap(AdCollectorConfig collector)
    {
        return new Dictionary<string, List<StagingProjectionConfig>>(StringComparer.OrdinalIgnoreCase)
        {
            ["default"] = collector.StagingProjection
                .Select(projection => new StagingProjectionConfig
                {
                    StagingColumn = projection.Key,
                    SqlExpression = projection.Value
                })
                .ToList()
        };
    }

    public LdapConnection GetLocalConnection(string dnsDomain)
    {
        try
        {
            // Create the context for the domain
            DirectoryContext context = new DirectoryContext(DirectoryContextType.Domain, dnsDomain);
            
            // 1. Correct Method: FindOne
            // Using LocatorOptions.WriteableRequired is common, but 
            // the default 'FindOne' is site-aware on Windows.
            DomainController dc = DomainController.FindOne(context);
            
            Console.WriteLine($"Connected to: {dc.Name} (Site: {dc.SiteName})");

            // 2. Setup the LDAP identifier using the FQDN of the discovered DC
            LdapDirectoryIdentifier identifier = new LdapDirectoryIdentifier(dc.Name, 636);;

            // 3. Pass 'null' for credentials to use the Context of the running process/user
            // AuthType.Negotiate is key for Kerberos/NTLM pass-through
            LdapConnection connection = new LdapConnection(identifier, null, AuthType.Negotiate);

            connection.SessionOptions.SecureSocketLayer = true;
            
            // 4. Bind to authenticate
            connection.Bind();

            return connection;
        }
        catch (ActiveDirectoryObjectNotFoundException)
        {
            throw new Exception($"No Domain Controller found for {dnsDomain}. Check DNS or Site coverage.");
        }
    }

    internal LdapConnection CreateConnection(AdDomainConfig domain, DataSourceConfig config)
    {
        // var identifier = new LdapDirectoryIdentifier(
        //     domain.DnsName,
        //     domain.Port ?? (domain.UseSsl ? 636 : 389),
        //     fullyQualifiedDnsHostName: true,
        //     connectionless: false);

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

        //var connection = new LdapConnection(identifier, credential, authType);
        var connection = GetLocalConnection(domain.DnsName);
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
        string collectorName,
        DateTime ingestedAtUtc,
        bool isFirstChunk,
        bool isLastChunk,
        bool enableMerge)
    {
        var batch = CreateBatch(
            config,
            datasetName: $"{config.Name}_{domain.Domain}_{collectorName}",
            data: data,
            isFirstChunk: isFirstChunk,
            isLastChunk: isLastChunk,
            ingestedAtUtc: ingestedAtUtc);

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
            "string" or "exchangeserver" => typeof(string),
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

}