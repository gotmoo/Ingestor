using Ingestor.Abstractions.Models;

namespace Ingestor.Abstractions.Interfaces;

public interface ISecretProvider
{
    string Name { get; }
    Task<string?> GetSecretAsync(SecretRequest request, CancellationToken cancellationToken = default);
}