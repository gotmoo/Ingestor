namespace Ingestor.Abstractions.Models;

public class ProxyConfig
{
    public bool Enabled { get; set; }
    public string Url { get; set; } = string.Empty;
    public bool UseDefaultCredentials { get; set; } = true;
}