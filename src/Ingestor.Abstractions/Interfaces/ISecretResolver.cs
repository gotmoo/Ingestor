using Ingestor.Abstractions.Models;

namespace Ingestor.Abstractions.Interfaces;

public interface ISecretResolver
{
    Task<string?> ResolveAsync(SecretRequest request, CancellationToken cancellationToken = default);
}
