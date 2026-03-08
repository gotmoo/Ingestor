namespace Ingestor.Abstractions.Models;

public class SecretReferenceConfig
{
    public string Provider { get; set; } = SecretProviderNames.JsonFile;

    /// <summary>
    /// Logical source/section name for grouped secrets. For JsonFile this maps to the top-level object name.
    /// Example: "CrowdStrike" or "1E".
    /// </summary>
    public string? SourceName { get; set; }

    /// <summary>
    /// Secret/property name within the source. For JsonFile this maps to the property inside the section.
    /// Example: "ClientSecret" or "CertThumbprint".
    /// </summary>
    public string? SecretName { get; set; }

    /// <summary>
    /// Provider-specific object identifier. Used primarily for CyberArk.
    /// </summary>
    public string? ObjectName { get; set; }
}