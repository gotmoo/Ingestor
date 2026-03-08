using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;

namespace Ingestor.Core.Secrets;

public static class ApiConfigSecretHydrator
{
    public static async Task HydrateAsync(
        DataSourceConfig config,
        ISecretResolver secretResolver,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(secretResolver);

        if (config.Api.SecretReferences.Count == 0)
        {
            return;
        }

        foreach (var entry in config.Api.SecretReferences)
        {
            var credentialKey = entry.Key;
            var reference = entry.Value;

            var request = new SecretRequest
            {
                Provider = reference.Provider,
                SourceName = reference.SourceName ?? config.Name,
                SecretName = reference.SecretName ?? credentialKey,
                ObjectName = reference.ObjectName
            };

            var secretValue = await secretResolver.ResolveAsync(request, cancellationToken);

            if (string.IsNullOrWhiteSpace(secretValue))
            {
                throw new InvalidOperationException(
                    $"Secret could not be resolved for credential '{credentialKey}' on datasource '{config.Name}'.");
            }

            config.Api.Credentials[credentialKey] = secretValue;
        }
    }
}