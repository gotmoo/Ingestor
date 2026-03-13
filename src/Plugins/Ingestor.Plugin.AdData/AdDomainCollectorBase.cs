using System.Data;
using System.DirectoryServices.Protocols;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;
using Ingestor.Plugin.AdData.Models;

namespace Ingestor.Plugin.AdData;

internal abstract class AdDomainCollectorBase
{
    private readonly AdDataPlugin _plugin;
    private readonly IIngestionLogger _logger;

    protected AdDomainCollectorBase(AdDataPlugin plugin, IIngestionLogger logger)
    {
        _plugin = plugin;
        _logger = logger;
    }

    protected AdDataPlugin Plugin => _plugin;
    protected IIngestionLogger Logger => _logger;

    protected abstract string CollectorName { get; }
    protected abstract string DatasetName { get; }
    protected abstract string TableName { get; }

    protected abstract AdCollectorConfig? GetCollectorConfig(AdPluginOptions options);

    protected virtual Type ResolveCollectorCalculatedPropertyType(string functionName)
    {
        throw new InvalidOperationException(
            $"Unsupported calculated property function '{functionName}' for {CollectorName}.");
    }

    protected virtual object EvaluateCollectorCalculatedProperty(
        string functionName,
        AdDomainConfig domain,
        SearchResultEntry entry)
    {
        throw new InvalidOperationException(
            $"Unsupported calculated property function '{functionName}' for {CollectorName}.");
    }

    public async Task<CollectorExecutionResult> CollectAsync(
        DataSourceConfig config,
        AdPluginOptions options,
        AdDomainConfig domain,
        IDataPipelineSink sink,
        CancellationToken cancellationToken = default)
    {
        var collector = GetCollectorConfig(options);
        if (collector is null)
        {
            Logger.LogStatus(
                $"{Plugin.Name}: {CollectorName} collector is not configured. Skipping domain '{domain.Domain}'.",
                1);
            return CollectorExecutionResult.CreateSkipped(CollectorName);
        }

        if (!collector.DomainIngestionTable.TryGetValue(domain.Domain, out var ingestionTableName) ||
            string.IsNullOrWhiteSpace(ingestionTableName))
        {
            Logger.LogStatus(
                $"{Plugin.Name}: Domain '{domain.Domain}' is not configured for {CollectorName} collection. Skipping.",
                1);
            return CollectorExecutionResult.CreateSkipped(CollectorName);
        }

        try
        {
            var chunkSize = Math.Max(1, config.Processing.ChunkSize);
            var collectedAtUtc = DateTime.UtcNow;
            var effectiveProperties = ResolveEffectiveProperties(collector, domain);

            Logger.LogStatus(
                $"{Plugin.Name}: Collecting {CollectorName} data from domain '{domain.Domain}' via '{domain.DnsName}'.",
                1);

            using var client = Plugin.CreateClient(domain, config);
            var searchBase = string.IsNullOrWhiteSpace(domain.SearchBase)
                ? await client.DiscoverDefaultNamingContextAsync(cancellationToken)
                : domain.SearchBase;

            Logger.LogStatus(
                $"{Plugin.Name}: Using search base '{searchBase}' for {CollectorName} domain '{domain.Domain}'.",
                1);

            var requestedAttributes = effectiveProperties.Keys.ToArray();
            var table = CreateTable(effectiveProperties, collector);
            var rowCountForDomain = 0;
            var isFirstChunk = true;

            await foreach (var entry in client.SearchWithRetryAsync(
                               searchBase,
                               collector.LdapFilter,
                               requestedAttributes,
                               cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();

                AddRow(table, domain, entry, effectiveProperties, collector);
                rowCountForDomain++;

                if (table.Rows.Count < chunkSize)
                    continue;

                await FlushBatchAsync(
                    config,
                    sink,
                    domain,
                    collector,
                    ingestionTableName,
                    table,
                    collectedAtUtc,
                    isFirstChunk,
                    cancellationToken);

                isFirstChunk = false;
                table = CreateTable(effectiveProperties, collector);
            }

            if (table.Rows.Count > 0)
            {
                await FlushBatchAsync(
                    config,
                    sink,
                    domain,
                    collector,
                    ingestionTableName,
                    table,
                    collectedAtUtc,
                    isFirstChunk,
                    cancellationToken);
            }

            Logger.LogStatus(
                $"{Plugin.Name}: Collected {rowCountForDomain} {CollectorName} record(s) from domain '{domain.Domain}'.",
                1);

            return CollectorExecutionResult.Success(CollectorName);
        }
        catch (Exception ex)
        {
            Logger.LogError($"{Plugin.Name}: {CollectorName} collection failed for domain '{domain.Domain}'.", ex);
            return CollectorExecutionResult.Failure(CollectorName, ex);
        }
    }

    private async Task FlushBatchAsync(
        DataSourceConfig config,
        IDataPipelineSink sink,
        AdDomainConfig domain,
        AdCollectorConfig collector,
        string ingestionTableName,
        DataTable table,
        DateTime collectedAtUtc,
        bool isFirstChunk,
        CancellationToken cancellationToken)
    {
        var batch = Plugin.CreateAdBatch(
            config,
            domain,
            table,
            DatasetName,
            collectedAtUtc,
            isFirstChunk: isFirstChunk,
            isLastChunk: false,
            enableMerge: false);

        batch.IngestionTable = ingestionTableName;
        batch.TruncateStaging = false;
        batch.TruncateIngestion = isFirstChunk && collector.TruncateIngestion;
        batch.RecreateIngestionTable = isFirstChunk && collector.RecreateIngestionTable;

        await sink.ProcessAsync(batch, cancellationToken);
    }

    private DataTable CreateTable(
        IReadOnlyDictionary<string, AdPropertyDefinition> properties,
        AdCollectorConfig collector)
    {
        var table = new DataTable(TableName);

        table.Columns.Add("Deleted", typeof(bool));
        table.Columns.Add("IngestedAtUtc", typeof(DateTime));

        foreach (var pair in properties)
        {
            table.Columns.Add(pair.Key, AdDataPlugin.ResolveColumnType(pair.Value.TypeName));
        }

        foreach (var calculatedProperty in collector.CalculatedProperties)
        {
            table.Columns.Add(
                calculatedProperty.Key,
                ResolveCalculatedPropertyType(calculatedProperty.Value.Function));
        }

        return table;
    }

    private void AddRow(
        DataTable table,
        AdDomainConfig domain,
        SearchResultEntry entry,
        IReadOnlyDictionary<string, AdPropertyDefinition> properties,
        AdCollectorConfig collector)
    {
        var row = table.NewRow();

        row["Deleted"] = false;

        foreach (var pair in properties)
        {
            row[pair.Key] = AdPropertyConverter.ReadAttributeValue(entry, pair.Key, pair.Value.TypeName);
        }

        foreach (var calculatedProperty in collector.CalculatedProperties)
        {
            row[calculatedProperty.Key] =
                EvaluateCalculatedProperty(calculatedProperty.Value.Function, domain, entry);
        }

        table.Rows.Add(row);
    }

    private Dictionary<string, AdPropertyDefinition> ResolveEffectiveProperties(
        AdCollectorConfig collector,
        AdDomainConfig domain)
    {
        if (collector.DomainOverrides.TryGetValue(domain.Domain, out var domainOverride) &&
            domainOverride.DomainProperties.Count > 0)
        {
            return new Dictionary<string, AdPropertyDefinition>(
                domainOverride.DomainProperties,
                StringComparer.OrdinalIgnoreCase);
        }

        return new Dictionary<string, AdPropertyDefinition>(
            collector.DefaultProperties,
            StringComparer.OrdinalIgnoreCase);
    }

    private Type ResolveCalculatedPropertyType(string functionName)
    {
        return functionName switch
        {
            "GetDomain" => typeof(string),
            "IsEnabled" => typeof(bool),
            "GetCollectionTime" => typeof(DateTime),
            "GetHomedriveServer" => typeof(string),
            "GetMailboxLocation" => typeof(string),
            _ => ResolveCollectorCalculatedPropertyType(functionName)
        };
    }

    private object EvaluateCalculatedProperty(
        string functionName,
        AdDomainConfig domain,
        SearchResultEntry entry)
    {
        return functionName switch
        {
            "GetDomain" => domain.Domain,
            "IsEnabled" => EvaluateIsEnabled(entry),
            "GetHomedriveServer" => AdPropertyConverter.GetHomedriveServer(entry) ,
            "GetMailboxLocation" => AdPropertyConverter.GetMailboxLocation(entry) ?? (object)DBNull.Value,
            _ => EvaluateCollectorCalculatedProperty(functionName, domain, entry)
        };
    }

    private static object EvaluateIsEnabled(SearchResultEntry entry)
    {
        var enabled = AdPropertyConverter.GetEnabled(entry);
        return enabled.HasValue ? enabled.Value : DBNull.Value;
    }
}