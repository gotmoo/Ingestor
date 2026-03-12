namespace Ingestor.Abstractions.Models;

public sealed class StagingProjectionConfig
{
    public string StagingColumn { get; init; } = string.Empty;
    public string SqlExpression { get; init; } = string.Empty;
}