using System.Data;
using System.DirectoryServices.Protocols;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;
using Ingestor.Plugin.AdData.Models;

namespace Ingestor.Plugin.AdData;

internal sealed class AdUserDomainCollector
{
    private readonly AdDataPlugin _plugin;
    private readonly IIngestionLogger _logger;

    public AdUserDomainCollector(AdDataPlugin plugin, IIngestionLogger logger)
    {
        _plugin = plugin;
        _logger = logger;
    }

    public async Task<CollectorExecutionResult> CollectAsync(
        DataSourceConfig config,
        AdPluginOptions options,
        AdDomainConfig domain,
        IDataPipelineSink sink,
        CancellationToken cancellationToken = default)
    {
        var collector = options.AdUser;
        if (collector is null)
        {
            _logger.LogStatus($"{_plugin.Name}: AdUser collector is not configured. Skipping domain '{domain.Domain}'.", 1);
            return CollectorExecutionResult.CreateSkipped("AdUser");
        }

        if (!collector.DomainIngestionTable.TryGetValue(domain.Domain, out var ingestionTableName) ||
            string.IsNullOrWhiteSpace(ingestionTableName))
        {
            _logger.LogStatus($"{_plugin.Name}: Domain '{domain.Domain}' is not configured for AdUser collection. Skipping.", 1);
            return CollectorExecutionResult.CreateSkipped("AdUser");
        }

        try
        {
            var chunkSize = Math.Max(1, config.Processing.ChunkSize);
            var collectedAtUtc = DateTime.UtcNow;
            var effectiveProperties = ResolveUserProperties(collector, domain);

            _logger.LogStatus(
                $"{_plugin.Name}: Collecting AdUser data from domain '{domain.Domain}' via '{domain.DnsName}'.",
                1);

            using var connection = _plugin.CreateConnection(domain, config);
            var searchBase = string.IsNullOrWhiteSpace(domain.SearchBase)
                ? AdDataPlugin.DiscoverDefaultNamingContext(connection)
                : domain.SearchBase;

            _logger.LogStatus(
                $"{_plugin.Name}: Using search base '{searchBase}' for AdUser domain '{domain.Domain}'.",
                1);

            var table = CreateUserTable(effectiveProperties, collector);
            var rowCountForDomain = 0;
            var isFirstChunk = true;

            foreach (var entry in SearchUsers(connection, searchBase, collector.LdapFilter, effectiveProperties.Keys, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();

                AddUserRow(table, domain, entry, effectiveProperties, collector);
                rowCountForDomain++;

                if (table.Rows.Count < chunkSize)
                    continue;

                var batch = _plugin.CreateAdBatch(
                    config,
                    domain,
                    table,
                    "Users",
                    collectedAtUtc,
                    isFirstChunk: isFirstChunk,
                    isLastChunk: false,
                    enableMerge: false);

                batch.IngestionTable = ingestionTableName;
                batch.TruncateStaging = false;
                batch.TruncateIngestion = isFirstChunk && collector.TruncateIngestion;
                batch.RecreateIngestionTable = isFirstChunk && collector.RecreateIngestionTable;

                await sink.ProcessAsync(batch, cancellationToken);

                isFirstChunk = false;
                table = CreateUserTable(effectiveProperties, collector);
            }

            if (table.Rows.Count > 0)
            {
                var batch = _plugin.CreateAdBatch(
                    config,
                    domain,
                    table,
                    "Users",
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

            _logger.LogStatus(
                $"{_plugin.Name}: Collected {rowCountForDomain} AdUser record(s) from domain '{domain.Domain}'.",
                1);

            return CollectorExecutionResult.Success("AdUser");
        }
        catch (Exception ex)
        {
            _logger.LogError($"{_plugin.Name}: AdUser collection failed for domain '{domain.Domain}'.", ex);
            return CollectorExecutionResult.Failure("AdUser", ex);
        }
    }

    private static Dictionary<string, AdPropertyDefinition> ResolveUserProperties(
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

    private static DataTable CreateUserTable(
        IReadOnlyDictionary<string, AdPropertyDefinition> properties,
        AdCollectorConfig collector)
    {
        var table = new DataTable("AdUser");

        table.Columns.Add("Deleted", typeof(bool));
        table.Columns.Add("CollectedAtUtc", typeof(DateTime));

        foreach (var pair in properties)
        {
            table.Columns.Add(pair.Key, AdDataPlugin.ResolveColumnType(pair.Value.TypeName));
        }

        foreach (var calculatedProperty in collector.CalculatedProperties)
        {
            table.Columns.Add(calculatedProperty.Key, ResolveCalculatedPropertyType(calculatedProperty.Value.Function));
        }

        return table;
    }

    private static Type ResolveCalculatedPropertyType(string functionName)
    {
        return functionName switch
        {
            "GetDomain" => typeof(string),
            "IsEnabled" => typeof(bool),
            "GetHomedriveServer" => typeof(string),
            "GetCollectionTime" => typeof(DateTime),
            _ => throw new InvalidOperationException($"Unsupported calculated property function '{functionName}'.")
        };
    }

    private static IEnumerable<SearchResultEntry> SearchUsers(
        LdapConnection connection,
        string searchBase,
        string ldapFilter,
        IReadOnlyCollection<string> attributes,
        CancellationToken cancellationToken)
    {
        var request = new SearchRequest(
            searchBase,
            ldapFilter,
            SearchScope.Subtree,
            attributes.ToArray());

        var pageControl = new PageResultRequestControl(1000);
        request.Controls.Add(pageControl);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var response = (SearchResponse)connection.SendRequest(request);

            foreach (SearchResultEntry entry in response.Entries)
            {
                yield return entry;
            }

            var pageResponse = response.Controls
                .OfType<PageResultResponseControl>()
                .FirstOrDefault();

            if (pageResponse?.Cookie is not { Length: > 0 })
                yield break;

            pageControl.Cookie = pageResponse.Cookie;
        }
    }

    private static void AddUserRow(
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
            row[pair.Key] = AdDataPlugin.ReadAttributeValue(entry, pair.Key, pair.Value.TypeName);
        }

        foreach (var calculatedProperty in collector.CalculatedProperties)
        {
            row[calculatedProperty.Key] = EvaluateCalculatedProperty(calculatedProperty.Value.Function, domain, entry);
        }

        table.Rows.Add(row);
    }

    private static object EvaluateCalculatedProperty(
        string functionName,
        AdDomainConfig domain,
        SearchResultEntry entry)
    {
        return functionName switch
        {
            "GetDomain" => domain.Domain,
            "IsEnabled" => EvaluateIsEnabled(entry),
            "GetHomedriveServer" => EvaluateHomeDriveServer(entry),
            "GetCollectionTime" => DateTime.UtcNow,
            _ => throw new InvalidOperationException($"Unsupported calculated property function '{functionName}'.")
        };
    }

    private static object EvaluateIsEnabled(SearchResultEntry entry)
    {
        var raw = AdDataPlugin.ReadAttributeValue(entry, "userAccountControl", "int32");
        if (raw is DBNull)
            return DBNull.Value;

        var value = Convert.ToInt32(raw);
        const int accountDisableFlag = 0x0002;
        return (value & accountDisableFlag) == 0;
    }

    private static object EvaluateHomeDriveServer(SearchResultEntry entry)
    {
        var raw = AdDataPlugin.ReadAttributeValue(entry, "homeDirectory", "string");
        if (raw is not string homeDirectory || string.IsNullOrWhiteSpace(homeDirectory))
            return DBNull.Value;

        var normalized = homeDirectory.Trim();
        if (!normalized.StartsWith(@"\\", StringComparison.Ordinal))
            return DBNull.Value;

        var segments = normalized
            .TrimStart('\\')
            .Split('\\', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return segments.Length > 0
            ? segments[0]
            : DBNull.Value;
    }
}