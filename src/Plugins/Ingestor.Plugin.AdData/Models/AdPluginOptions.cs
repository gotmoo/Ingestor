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

        var options = JsonSerializer.Deserialize<AdPluginOptionsDto>(
            config.PluginConfiguration.GetRawText(),
            CreateSerializerOptions())
            ?? throw new InvalidOperationException("PluginConfiguration could not be deserialized.");

        return Normalize(options);
    }

    private static AdPluginOptions Normalize(AdPluginOptionsDto options)
    {
        return new AdPluginOptions
        {
            Domains = options.Domains ?? [],
            AdUser = options.AdUser is null ? null : NormalizeCollector(options.AdUser),
            AdComputer = options.AdComputer is null ? null : NormalizeCollector(options.AdComputer)
        };
    }

    private static AdCollectorConfig NormalizeCollector(AdCollectorConfigDto collector)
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
            DefaultProperties = ToPropertyDefinitionDictionary(collector.DefaultProperties),
            CalculatedProperties = ToCaseInsensitiveDictionary(collector.CalculatedProperties),
            StagingProjection = ToCaseInsensitiveDictionary(collector.StagingProjection),
            DomainOverrides = ToDomainOverrideDictionary(collector.DomainOverrides)
        };
    }

    private static Dictionary<string, AdPropertyDefinition> ToPropertyDefinitionDictionary(
        IDictionary<string, string>? source)
    {
        var result = new Dictionary<string, AdPropertyDefinition>(StringComparer.OrdinalIgnoreCase);

        if (source is null)
            return result;

        foreach (var pair in source)
        {
            if (string.IsNullOrWhiteSpace(pair.Key))
                continue;

            result[pair.Key] = new AdPropertyDefinition
            {
                Name = pair.Key,
                TypeName = string.IsNullOrWhiteSpace(pair.Value) ? "string" : pair.Value
            };
        }

        return result;
    }

    private static Dictionary<string, AdDomainOverrideConfig> ToDomainOverrideDictionary(
        IDictionary<string, AdDomainOverrideConfigDto>? source)
    {
        var result = new Dictionary<string, AdDomainOverrideConfig>(StringComparer.OrdinalIgnoreCase);

        if (source is null)
            return result;

        foreach (var pair in source)
        {
            if (string.IsNullOrWhiteSpace(pair.Key))
                continue;

            result[pair.Key] = new AdDomainOverrideConfig
            {
                DomainProperties = ToPropertyDefinitionDictionary(pair.Value?.DomainProperties)
            };
        }

        return result;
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

internal sealed class AdPluginOptionsDto
{
    public List<AdDomainConfig> Domains { get; init; } = [];
    public AdCollectorConfigDto? AdUser { get; init; }
    public AdCollectorConfigDto? AdComputer { get; init; }
}

internal sealed class AdCollectorConfigDto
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

    public Dictionary<string, string> DefaultProperties { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, AdCalculatedPropertyDefinition> CalculatedProperties { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string> StagingProjection { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, AdDomainOverrideConfigDto> DomainOverrides { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);
}

internal sealed class AdDomainOverrideConfigDto
{
    public Dictionary<string, string> DomainProperties { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);
}