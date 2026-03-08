namespace Ingestor.Abstractions.Models;

public class SqlConfig
{
    public string IngestionTable { get; set; } = string.Empty;
    public string StagingTable { get; set; } = string.Empty;
    public string FinalTable { get; set; } = string.Empty;
    public string MergeStoredProcedure { get; set; } = string.Empty;

    public bool TruncateIngestion { get; set; } = true;
    public bool TruncateStaging { get; set; } = true;
    public bool RecreateIngestionTable { get; set; } = false;

    public Dictionary<string, string> ColumnMapping { get; set; } = new(); // Ingestion -> Staging
    public string? PreProcessSql { get; set; }
}

