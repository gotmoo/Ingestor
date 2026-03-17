using System.Data;
using System.DirectoryServices.Protocols;
using System.Net;
using Ingestor.Abstractions.Attributes;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;
using Ingestor.Core.DataSources;
using Ingestor.Plugin.DomainGroupMembers.Models;
namespace Ingestor.Plugin.DomainGroupMembers;

[DataSourcePlugin("DomainGroupMembers")]
public class DomainGroupMembersPlugin : BaseDataSource
{
    private static readonly AdCollectorDefinition DaasCollectorDefinition = new(
        CollectorName: "DaaS",
        DatasetName: "GroupMembers",
        TableName: "DaasGroupMembers",
        Selector: options => options.DaasMembers);

    public override string Name => "DomainGroupMembers";

    public override PluginManifest Manifest => new()
    {
        Name = "DomainGroupMembers",
        Product = "ActiveDirectory",
        Frequency = "Daily",
        Description = "Collects group membership data from the configured group sets."
    };

    public DomainGroupMembersPlugin(IIngestionLogger logger, ApiConfig apiConfig)
        : base(logger, apiConfig)
    {
    }

    public override async Task ExecuteAsync(
        DataSourceConfig config,
        IDataPipelineSink sink,
        CancellationToken cancellationToken = default)
    {
        var options = DomainGroupMemberPluginOptions.FromConfig(config);

        if (options.Domains.Count == 0)
        {
            throw new InvalidOperationException($"{Name}: At least one domain must be configured.");
        }

        if (options.Domains.Count > 1)
        {
            throw new InvalidOperationException(
                $"{Name}: This collector currently supports only a single LDAP domain per run.");
        }

        Logger.LogStatus($"{Name}: Starting group membership collection.", 1);

        var domain = options.Domains[0];
        var collector = new CollectGroupMembers(this, Logger, DaasCollectorDefinition);
        var result = await collector.CollectAsync(config, options, domain, sink, cancellationToken);

        if (!result.Succeeded)
        {
            throw result.Exception ?? new InvalidOperationException(
                $"{Name}: Collector '{result.CollectorName}' failed.");
        }

        Logger.LogStatus(
            $"{Name}: LDAP collection completed for domain '{domain.Domain}'.",
            1);
    }

    internal DatasetBatch CreateBatch(
        DataSourceConfig config,
        AdDomainConfig domain,
        DataTable data,
        string datasetName,
        DateTime collectedAtUtc,
        bool isFirstChunk,
        bool isLastChunk,
        bool enableMerge)
    {
        return new DatasetBatch
        {
            PluginName = Name,
            DatasetName = datasetName,
            Data = data,
            IngestedAtUtc = collectedAtUtc,
            IsFirstChunk = isFirstChunk,
            IsLastChunk = isLastChunk,
            TypeHints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        };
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
}