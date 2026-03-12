using System.Data;

namespace Ingestor.Abstractions.Models;

public sealed class PipelineProjectionRequest
{
    public string PluginName { get; init; } = string.Empty;
    public string DatasetName { get; init; } = string.Empty;
    public string StagingTable { get; init; } = string.Empty;
    public string IngestionTable { get; init; } = string.Empty;

    // Projections["default"] for default projection
    // Projections["IngestionTable"] to override
    public Dictionary<string, List<StagingProjectionConfig>> Projections { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);
}