using Ingestor.Abstractions.Models;

namespace Ingestor.Plugin.AdData.Models;

internal sealed class AdDomainConfig
{
    public required string Domain { get; init; }
    public required string DnsName { get; init; }
    public required bool IsRequired { get; init; }
    public string? SearchBase { get; init; }

    public int LdapPort { get; init; } = 389;
    public string LdapProtocol { get; init; } = "LDAP";
    public bool IgnoreCertificateValidationErrors { get; init; }
    public string Authentication { get; init; } = "DefaultCredentials";
    public Dictionary<string, SecretReferenceConfig> SecretReferences { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    // Transitional compatibility members for in-progress collector refactoring.
    public string? IngestionTableName { get; init; }
    public Dictionary<string, AdPropertyDefinition> UserProperties { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);
    public bool ReplaceUserProperties { get; init; }
    public string? Username { get; set; }
    public string? Password { get; set; }

    public bool UseSsl => string.Equals(LdapProtocol, "LDAPS", StringComparison.OrdinalIgnoreCase);
    public int? Port => LdapPort;
}