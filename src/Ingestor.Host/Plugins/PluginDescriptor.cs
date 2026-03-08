namespace Ingestor.Host.Plugins;

public class PluginDescriptor
{
    public string DisplayName { get; set; } = string.Empty;
    public string PluginName { get; set; } = string.Empty;
    public string AssemblyPath { get; set; } = string.Empty;
    public DateTime Modified { get; set; }
    public string? TypeName { get; set; }
    public string Status { get; set; } = "Unknown";
}
