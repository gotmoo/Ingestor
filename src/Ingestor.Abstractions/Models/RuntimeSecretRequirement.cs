namespace Ingestor.Abstractions.Models;

public sealed class RuntimeSecretRequirement
{
    public string RuntimeKey { get; init; } = string.Empty;
    public bool Required { get; init; } = true;
    public string? Description { get; init; }
    public SecretReferenceConfig Reference { get; init; } = new();
}