using System.Data;

namespace Ingestor.Abstractions.Models;

public class DatasetBatch
{
    public string PluginName { get; set; } = string.Empty;
    public string DatasetName { get; set; } = string.Empty;

    public DataTable Data { get; set; } = new();

    public string IngestionTable { get; set; } = string.Empty;
    public string StagingTable { get; set; } = string.Empty;
    public string FinalTable { get; set; } = string.Empty;
    public string? MergeStoredProcedure { get; set; }

    public bool TruncateIngestion { get; set; }
    public bool TruncateStaging { get; set; }
    public bool RecreateIngestionTable { get; set; }
    
    public bool IsFirstChunk { get; set; }
    public bool IsLastChunk { get; set; }
    
    public Dictionary<string, string> ColumnMapping { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string> TypeHints { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, FieldTransformConfig> FieldTransforms { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public DateTime? CollectedAtUtc { get; set; }
}