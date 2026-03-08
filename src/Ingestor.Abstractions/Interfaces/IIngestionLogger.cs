namespace Ingestor.Abstractions.Interfaces;

public interface IIngestionLogger
{
    Guid RequestId { get; }
    void LogStatus(string status, int logLevel = 2, string detail = "");
    void LogError(string status, Exception ex);
    Task<int> GetFinalRecordCountAsync(string tableName);
}