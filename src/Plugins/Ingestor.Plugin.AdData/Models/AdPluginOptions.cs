using System.Text.Json;
using Ingestor.Abstractions.Models;

namespace Ingestor.Plugin.AdData.Models;

internal sealed class AdPluginOptions
{
    public List<AdDomainConfig> Domains { get; init; } = [];
    public AdCollectorConfig? AdUser { get; init; }
    public AdCollectorConfig? AdComputer { get; init; }

    public IReadOnlyDictionary<string, AdPropertyDefinition> DefaultUserProperties =>
        AdUser?.DefaultProperties ?? EmptyProperties;

    public IReadOnlyDictionary<string, AdPropertyDefinition> DefaultComputerProperties =>
        AdComputer?.DefaultProperties ?? EmptyProperties;

    private static readonly Dictionary<string, AdPropertyDefinition> EmptyProperties =
        new(StringComparer.OrdinalIgnoreCase);

    public static AdPluginOptions FromConfig(DataSourceConfig config)
    {
        if (config.PluginConfiguration.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            throw new InvalidOperationException(
                "PluginConfiguration is required and must contain the AdData plugin configuration object.");
        }

        if (config.PluginConfiguration.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("PluginConfiguration must be a JSON object.");
        }

        var options = JsonSerializer.Deserialize<AdPluginOptions>(
            config.PluginConfiguration.GetRawText(),
            CreateSerializerOptions())
            ?? throw new InvalidOperationException("PluginConfiguration could not be deserialized.");

        return Normalize(options);
    }

    private static AdPluginOptions Normalize(AdPluginOptions options)
    {
        return new AdPluginOptions
        {
            Domains = options.Domains ?? [],
            AdUser = options.AdUser is null ? null : NormalizeCollector(options.AdUser),
            AdComputer = options.AdComputer is null ? null : NormalizeCollector(options.AdComputer)
        };
    }

    private static AdCollectorConfig NormalizeCollector(AdCollectorConfig collector)
    {
        return new AdCollectorConfig
        {
            DomainIngestionTable = ToCaseInsensitiveDictionary(collector.DomainIngestionTable),
            LdapFilter = collector.LdapFilter,
            StagingTable = collector.StagingTable,
            FinalTable = collector.FinalTable,
            MergeProcedure = collector.MergeProcedure,
            TruncateIngestion = collector.TruncateIngestion,
            TruncateStaging = collector.TruncateStaging,
            RecreateIngestionTable = collector.RecreateIngestionTable,
            DefaultProperties = ToCaseInsensitiveDictionary(collector.DefaultProperties),
            CalculatedProperties = ToCaseInsensitiveDictionary(collector.CalculatedProperties),
            StagingProjection = ToCaseInsensitiveDictionary(collector.StagingProjection),
            DomainOverrides = ToCaseInsensitiveDictionary(collector.DomainOverrides)
        };
    }

    private static Dictionary<string, TValue> ToCaseInsensitiveDictionary<TValue>(IDictionary<string, TValue>? source)
    {
        var result = new Dictionary<string, TValue>(StringComparer.OrdinalIgnoreCase);

        if (source is null)
            return result;

        foreach (var pair in source)
        {
            if (string.IsNullOrWhiteSpace(pair.Key))
                continue;

            result[pair.Key] = pair.Value;
        }

        return result;
    }

    private static JsonSerializerOptions CreateSerializerOptions() => new()
    {
        PropertyNameCaseInsensitive = true
    };
}

internal sealed class AdCollectorConfig
{
    public Dictionary<string, string> DomainIngestionTable { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    public string LdapFilter { get; init; } = string.Empty;
    public string StagingTable { get; init; } = string.Empty;
    public string FinalTable { get; init; } = string.Empty;
    public string MergeProcedure { get; init; } = string.Empty;
    public bool TruncateIngestion { get; init; }
    public bool TruncateStaging { get; init; }
    public bool RecreateIngestionTable { get; init; }

    public Dictionary<string, AdPropertyDefinition> DefaultProperties { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, AdCalculatedPropertyDefinition> CalculatedProperties { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string> StagingProjection { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, AdDomainOverrideConfig> DomainOverrides { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    public bool IncludesDomain(string domain) => DomainIngestionTable.ContainsKey(domain);
}

internal sealed class AdCalculatedPropertyDefinition
{
    public string Function { get; init; } = string.Empty;
}

internal sealed class AdDomainOverrideConfig
{
    public Dictionary<string, AdPropertyDefinition> DomainProperties { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);
}