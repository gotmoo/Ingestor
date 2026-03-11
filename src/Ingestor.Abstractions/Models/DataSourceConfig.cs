using System.Text.Json;

namespace Ingestor.Abstractions.Models;

/// <summary>
/// Configuration for a data source ingestion pipeline
/// </summary>
public class DataSourceConfig
{
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;

    // Plugin Configuration
    public JsonElement PluginConfiguration { get; set; } = new();
    public Dictionary<string, string> PluginParameters { get; set; } = new();
    public ApiConfig Api { get; set; } = new();


    // Data Processing
    public ProcessingConfig Processing { get; set; } = new();

    // SQL Configuration
    public SqlConfig Sql { get; set; } = new();

    // Notification settings
    public NotificationConfig Notifications { get; set; } = new();

    // Resolved credentials
    public Dictionary<string, string> RuntimeSecrets { get; set; } = new();
}
