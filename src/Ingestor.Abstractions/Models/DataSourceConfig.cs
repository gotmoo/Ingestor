namespace Ingestor.Abstractions.Models;

/// <summary>
/// Configuration for a data source ingestion pipeline
/// </summary>
public class DataSourceConfig
{
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;

    // API Configuration
    public ApiConfig Api { get; set; } = new();
    public Dictionary<string, string> PluginParameters { get; set; } = new();

    // Data Processing
    public ProcessingConfig Processing { get; set; } = new();

    // SQL Configuration
    public SqlConfig Sql { get; set; } = new();

    // Notification settings
    public NotificationConfig Notifications { get; set; } = new();
}
