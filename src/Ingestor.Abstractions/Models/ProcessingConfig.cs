namespace Ingestor.Abstractions.Models;

public class ProcessingConfig
{
    public int ChunkSize { get; set; } = 5000;
    public Dictionary<string, FieldTransformConfig> FieldTransforms { get; set; } = new();
    public Dictionary<string, string> TypeHints { get; set; } = new(); // Field -> SQL type hints
}