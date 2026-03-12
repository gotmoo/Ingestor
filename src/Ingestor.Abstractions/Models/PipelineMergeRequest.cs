namespace Ingestor.Abstractions.Models;

public sealed class PipelineMergeRequest
{
    public string PluginName { get; init; } = string.Empty;
    public string DatasetName { get; init; } = string.Empty;
    public string StagingTable { get; init; } = string.Empty;
    public string FinalTable { get; init; } = string.Empty;
    public string MergeStoredProcedure { get; init; } = string.Empty;
}