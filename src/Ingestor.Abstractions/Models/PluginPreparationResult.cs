namespace Ingestor.Abstractions.Models;


public sealed class PluginPreparationResult
{
    public List<PluginValidationMessage> Messages { get; init; } = [];
    public List<RuntimeSecretRequirement> RequiredSecrets { get; init; } = [];

    public bool HasErrors => Messages.Any(x => x.Severity == PluginValidationSeverity.Error);
}