using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;

namespace Ingestor.Core.Secrets;

public class SecretResolver : ISecretResolver
{
    private readonly Dictionary<string, ISecretProvider> _providers;

    public SecretResolver(IEnumerable<ISecretProvider> providers)
    {
        _providers = providers.ToDictionary(
            p => p.Name,
            p => p,
            StringComparer.OrdinalIgnoreCase);
    }

    public async Task<string?> ResolveAsync(SecretRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Provider))
        {
            throw new InvalidOperationException("Secret request provider was not specified.");
        }

        if (!_providers.TryGetValue(request.Provider, out var provider))
        {
            throw new InvalidOperationException(
                $"No secret provider registered for '{request.Provider}'.");
        }

        return await provider.GetSecretAsync(request, cancellationToken);
    }
}