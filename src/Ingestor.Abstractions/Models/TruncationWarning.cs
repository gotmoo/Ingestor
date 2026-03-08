namespace Ingestor.Abstractions.Models;

public class TruncationWarning
{
    public string ColumnName { get; set; } = string.Empty;
    public string? TargetTable { get; set; }
    public string? DataSource { get; set; }

    public int MaxLength { get; set; }
    public int ActualLength { get; set; }
    public int OccurrenceCount { get; set; }

    public string? SampleValue { get; set; }
    public string? LongestValue { get; set; }

}