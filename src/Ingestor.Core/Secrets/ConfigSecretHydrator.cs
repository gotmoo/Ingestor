using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;

namespace Ingestor.Core.Secrets;

public static class ConfigSecretHydrator
{
    public static async Task HydrateAsync(
        DataSourceConfig config,
        ISecretResolver secretResolver,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(secretResolver);

        await HydrateApiSecretsAsync(config, secretResolver, cancellationToken);
    }

    private static async Task HydrateApiSecretsAsync(
        DataSourceConfig config,
        ISecretResolver secretResolver,
        CancellationToken cancellationToken)
    {
        if (config.Api.SecretReferences.Count == 0)
        {
            return;
        }

        foreach (var entry in config.Api.SecretReferences)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var runtimeKey = BuildApiRuntimeSecretKey(entry.Key);
            var reference = entry.Value;

            var request = new SecretRequest
            {
                Provider = reference.Provider,
                SourceName = reference.SourceName ?? config.Name,
                SecretName = reference.SecretName ?? entry.Key,
                ObjectName = reference.ObjectName
            };

            var secretValue = await secretResolver.ResolveAsync(request, cancellationToken);

            if (string.IsNullOrWhiteSpace(secretValue))
            {
                throw new InvalidOperationException(
                    $"Secret could not be resolved for runtime secret '{runtimeKey}' on datasource '{config.Name}'.");
            }

            config.RuntimeSecrets[runtimeKey] = secretValue;
        }
    }

    private static string BuildApiRuntimeSecretKey(string secretName)
    {
        return $"Api:{secretName}";
    }
}