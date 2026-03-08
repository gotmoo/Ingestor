namespace Ingestor.Abstractions.Models;

public class SecretRequest
{
    public string Provider { get; set; } = string.Empty;
    public string? SourceName { get; set; }
    public string? SecretName { get; set; }
    public string? ObjectName { get; set; }
}