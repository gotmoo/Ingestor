using System.Text.Json;

namespace Ingestor.Abstractions.Models;

public class ApiConfig
{
    public string BaseUrl { get; set; } = string.Empty;
    public string AuthType { get; set; } = "OAuth2"; // OAuth2, Bearer, Basic, ApiKey
    // public Dictionary<string, string> Credentials { get; set; } = new();
    public Dictionary<string, SecretReferenceConfig> SecretReferences { get; set; } = new();
    public Dictionary<string, string> ApiParameters { get; set; } = new();
    public string SaveProjectionQueries { get; set; } = "OnError";
    public string ProjectionQueriesLogLocation { get; set; } = @"c:\temp\ProjectionQueries\";
    public ProxyConfig? Proxy { get; set; }
    public int TimeoutSeconds { get; set; } = 120;
    public int MaxRetries { get; set; } = 3;
}