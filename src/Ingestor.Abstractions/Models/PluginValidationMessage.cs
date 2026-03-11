namespace Ingestor.Abstractions.Models;

public sealed class PluginValidationMessage
{
    public PluginValidationSeverity Severity { get; init; } = PluginValidationSeverity.Error;
    public string Code { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string? Path { get; init; }
}