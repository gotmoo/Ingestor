using System.Data;

namespace Ingestor.Abstractions.Models;

public sealed class PipelineUpdateRowsRequest
{
    public string PluginName { get; init; } = string.Empty;
    public string DatasetName { get; init; } = string.Empty;
    public string TargetTable { get; init; } = string.Empty;
    public DataTable Data { get; init; } = new();
    public IReadOnlyList<string> MatchColumns { get; init; } = [];
    public IReadOnlyList<string> UpdateColumns { get; init; } = [];
    public int CommandTimeoutSeconds { get; init; } = 600;
}