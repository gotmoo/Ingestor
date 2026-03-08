namespace Ingestor.Abstractions.Models;

public class IngestionResult
{
    public string DataSourceName { get; set; } = string.Empty;
    public bool Success { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public TimeSpan Duration => EndTime - StartTime;

    public int RecordsFetched { get; set; }
    public int RecordsInserted { get; set; }
    public int RecordsInFinalTable { get; set; }

    public List<string> Warnings { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    public List<TruncationWarning> Truncations { get; set; } = new();

}