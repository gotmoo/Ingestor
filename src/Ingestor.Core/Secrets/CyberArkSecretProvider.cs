using System.Net;
using System.Text.Json.Nodes;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;

namespace Ingestor.Core.Secrets;

public class CyberArkSecretProvider : ISecretProvider, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly CyberArkOptions _options;

    public string Name => SecretProviderNames.CyberArk;

    public CyberArkSecretProvider(CyberArkOptions options)
    {
        _options = options;

        var handler = new HttpClientHandler
        {
            UseDefaultCredentials = options.UseDefaultCredentials,
            Credentials = CredentialCache.DefaultCredentials
        };

        _httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds)
        };
    }

    public async Task<string?> GetSecretAsync(SecretRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            throw new InvalidOperationException("CyberArk BaseUrl is not configured.");
        }

        if (string.IsNullOrWhiteSpace(_options.AppId))
        {
            throw new InvalidOperationException("CyberArk AppId is not configured.");
        }

        if (string.IsNullOrWhiteSpace(request.ObjectName))
        {
            throw new InvalidOperationException("CyberArk secret resolution requires ObjectName.");
        }

        var endpoint = _options.BaseUrl.TrimEnd('/') + "/" + _options.AccountsEndpointPath.TrimStart('/');

        var query = $"AppID={Uri.EscapeDataString(_options.AppId)}&Object={Uri.EscapeDataString(request.ObjectName)}";
        var url = $"{endpoint}?{query}";

        using var response = await _httpClient.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        var json = JsonNode.Parse(content)?.AsObject();

        return json?["Content"]?.GetValue<string>()
               ?? json?["content"]?.GetValue<string>()
               ?? json?["Password"]?.GetValue<string>()
               ?? json?["password"]?.GetValue<string>()
               ?? json?["Secret"]?.GetValue<string>()
               ?? json?["secret"]?.GetValue<string>();
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}