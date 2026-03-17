using System.Text.Json;
using System.Text.Json.Serialization;
using Ingestor.Abstractions.Models;

namespace Ingestor.Plugin.DomainGroupMembers.Models;

internal sealed class DomainGroupMemberPluginOptions
{
    public List<AdDomainConfig> Domains { get; init; } = [];
    public DomainGroupMemberCollectorConfig? DaasMembers { get; init; }
    public DomainGroupMemberCollectorConfig? MvwMembers { get; init; }
    public DomainGroupMemberCollectorConfig? SccmMembers { get; init; }

    public static DomainGroupMemberPluginOptions FromConfig(DataSourceConfig config)
    {
        if (config.PluginConfiguration.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            throw new InvalidOperationException(
                "PluginConfiguration is required and must contain the DomainGroupMembers plugin configuration object.");
        }

        if (config.PluginConfiguration.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("PluginConfiguration must be a JSON object.");
        }

        var options = JsonSerializer.Deserialize<DomainGroupMembersPluginOptionsDto>(
            config.PluginConfiguration.GetRawText(),
            CreateSerializerOptions())
            ?? throw new InvalidOperationException("PluginConfiguration could not be deserialized.");

        return Normalize(options);
    }

    private static DomainGroupMemberPluginOptions Normalize(DomainGroupMembersPluginOptionsDto options)
    {
        return new DomainGroupMemberPluginOptions
        {
            Domains = options.Domains ?? [],
            DaasMembers = options.DaasMembers is null ? null : NormalizeCollector(options.DaasMembers),
            MvwMembers = options.MvwMembers is null ? null : NormalizeCollector(options.MvwMembers),
            SccmMembers = options.SccmMembers is null ? null : NormalizeCollector(options.SccmMembers)
        };
    }

    private static DomainGroupMemberCollectorConfig NormalizeCollector(DomainGroupMembersCollectorConfigDto collector)
    {
        return new DomainGroupMemberCollectorConfig
        {
            LdapFilter = collector.LdapFilter,
            IngestionTable = collector.IngestionTable,
            FinalTable = collector.FinalTable,
            UserResolveProcedure = collector.UserResolveProcedure,
            GetUnresolvedUsersProcedure = collector.GetUnresolvedUsersProcedure,
            MergeProcedure = collector.MergeProcedure,
            TruncateIngestion = collector.TruncateIngestion
        };
    }

    private static JsonSerializerOptions CreateSerializerOptions() => new()
    {
        PropertyNameCaseInsensitive = true
    };
}

internal sealed class DomainGroupMemberCollectorConfig
{
    public string LdapFilter { get; init; } = string.Empty;
    public string IngestionTable { get; init; } = string.Empty;
    public string FinalTable { get; init; } = string.Empty;
    public string UserResolveProcedure { get; init; } = string.Empty;
    public string GetUnresolvedUsersProcedure { get; init; } = string.Empty;
    public string MergeProcedure { get; init; } = string.Empty;
    public bool TruncateIngestion { get; init; }
}

internal sealed class DomainGroupMembersPluginOptionsDto
{
    public List<AdDomainConfig> Domains { get; init; } = [];

    [JsonPropertyName("DaasMembers")]
    public DomainGroupMembersCollectorConfigDto? DaasMembers { get; init; }

    [JsonPropertyName("MvwMembers")]
    public DomainGroupMembersCollectorConfigDto? MvwMembers { get; init; }

    [JsonPropertyName("SccmMembers")]
    public DomainGroupMembersCollectorConfigDto? SccmMembers { get; init; }
}

internal sealed class DomainGroupMembersCollectorConfigDto
{
    public string LdapFilter { get; init; } = string.Empty;
    public string IngestionTable { get; init; } = string.Empty;
    public string FinalTable { get; init; } = string.Empty;
    public string UserResolveProcedure { get; init; } = string.Empty;
    public string GetUnresolvedUsersProcedure { get; init; } = string.Empty;
    public string MergeProcedure { get; init; } = string.Empty;
    public bool TruncateIngestion { get; init; }
}