namespace Ingestor.Abstractions.Models;

public sealed class PipelineQueryProcedure
{
    public string PluginName { get; init; } = string.Empty;
    public string DatasetName { get; init; } = string.Empty;
    public string ProcedureName { get; init; } = string.Empty;
    public string SchemaName { get; init; } = "dbo";
    public int CommandTimeoutSeconds { get; init; } = 600;
}