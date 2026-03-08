using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;

namespace Ingestor.Core.Secrets;

public static class ApiSecretMaterializer
{
    public static async Task<Dictionary<string, string>> BuildResolvedCredentialsAsync(
        string defaultSourceName,
        ApiConfig apiConfig,
        ISecretResolver secretResolver,
        CancellationToken cancellationToken = default)
    {
        var credentials = new Dictionary<string, string>(apiConfig.Credentials, StringComparer.OrdinalIgnoreCase);

        foreach (var reference in apiConfig.SecretReferences)
        {
            var credentialKey = reference.Key;
            var config = reference.Value;

            var request = new SecretRequest
            {
                Provider = config.Provider,
                SourceName = config.SourceName ?? defaultSourceName,
                SecretName = config.SecretName ?? credentialKey,
                ObjectName = config.ObjectName
            };

            var resolvedSecret = await secretResolver.ResolveAsync(request, cancellationToken);

            if (!string.IsNullOrWhiteSpace(resolvedSecret))
            {
                credentials[credentialKey] = resolvedSecret;
            }
        }

        return credentials;
    }
}