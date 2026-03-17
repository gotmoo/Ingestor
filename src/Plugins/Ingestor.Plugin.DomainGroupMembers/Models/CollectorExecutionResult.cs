namespace Ingestor.Plugin.DomainGroupMembers.Models;

internal sealed record CollectorExecutionResult(string CollectorName, bool Succeeded, bool Skipped, Exception? Exception = null)
{
    public static CollectorExecutionResult Success(string collectorName) => new(collectorName, true, false);
    public static CollectorExecutionResult CreateSkipped(string collectorName) => new(collectorName, true, true);
    public static CollectorExecutionResult Failure(string collectorName, Exception exception) => new(collectorName, false, false, exception);
}