using System.Text.Json.Nodes;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;

namespace Ingestor.Core.Secrets;

public class JsonFileSecretProvider : ISecretProvider
{
    private readonly string _jsonFilePath;

    public string Name => SecretProviderNames.JsonFile;

    public JsonFileSecretProvider(string jsonFilePath)
    {
        _jsonFilePath = jsonFilePath;
    }

    public async Task<string?> GetSecretAsync(SecretRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_jsonFilePath) || !File.Exists(_jsonFilePath))
        {
            return null;
        }

        var sourceName = request.SourceName ?? request.ObjectName;
        var secretName = request.SecretName;

        if (string.IsNullOrWhiteSpace(sourceName))
        {
            throw new InvalidOperationException("JsonFile secret resolution requires SourceName or ObjectName.");
        }

        if (string.IsNullOrWhiteSpace(secretName))
        {
            throw new InvalidOperationException("JsonFile secret resolution requires SecretName.");
        }

        var json = await File.ReadAllTextAsync(_jsonFilePath, cancellationToken);
        var root = JsonNode.Parse(json)?.AsObject();

        var sourceNode = root?[sourceName]?.AsObject();
        var secretNode = sourceNode?[secretName];

        return secretNode?.GetValue<string>();
    }
}