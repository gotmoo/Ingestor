namespace Ingestor.Abstractions.Models;

public sealed class StagingTruncationRequest
{
    public string PluginName { get; init; } = string.Empty;
    public string DatasetName { get; init; } = string.Empty;
    public string StagingTable { get; init; } = string.Empty;
}