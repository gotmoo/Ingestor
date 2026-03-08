namespace Ingestor.Abstractions.Models;

public class FieldTransformConfig
{
    public string Type { get; set; } = string.Empty; // "Join", "Reverse", "Custom"
    public string? Delimiter { get; set; }
    public string? CustomExpression { get; set; }
    public HashSet<string> Properties { get; set; } = [];
}