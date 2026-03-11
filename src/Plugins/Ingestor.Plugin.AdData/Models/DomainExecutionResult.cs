namespace Ingestor.Plugin.AdData.Models;

internal sealed record DomainExecutionResult(
    string Domain,
    bool IsRequired,
    bool Succeeded,
    int CollectorsAttempted,
    int CollectorsSucceeded,
    int CollectorsFailed,
    IReadOnlyList<CollectorExecutionResult> CollectorResults,
    Exception? Exception);