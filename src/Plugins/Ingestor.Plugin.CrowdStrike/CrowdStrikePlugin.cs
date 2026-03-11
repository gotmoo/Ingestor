using System.Data;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ingestor.Abstractions.Attributes;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;
using Ingestor.Core.DataSources;
using Ingestor.Core.Secrets;

namespace Ingestor.Plugin.CrowdStrike;

/// <summary>
/// CrowdStrike API data source implementation
/// Fetches device information with pagination and chunking
/// </summary>
[DataSourcePlugin("CrowdStrike")]
public class CrowdStrikePlugin : BaseDataSource
{
    public override string Name => "CrowdStrike";

    public override PluginManifest Manifest => new()
    {
        Name = "CrowdStrike",
        Product = "CrowdStrike",
        Frequency = "Daily",
        Description = "Collects CrowdStrike detail data from the API."
    };

    public CrowdStrikePlugin(
        IIngestionLogger logger,
        ApiConfig apiConfig)
        : base(logger, apiConfig)
    {
    }

    private string? _accessToken;
    private DateTime _tokenExpiration;
    // private readonly ApiConfig _apiConfig;

        public override Task<PluginPreparationResult> PrepareAsync(
        DataSourceConfig config,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var result = new PluginPreparationResult();

        if (string.IsNullOrWhiteSpace(config.Api.BaseUrl))
        {
            result.Messages.Add(new PluginValidationMessage
            {
                Severity = PluginValidationSeverity.Error,
                Code = "MISSING_BASE_URL",
                Message = $"{Name}: Api.BaseUrl is required.",
                Path = "Api.BaseUrl"
            });
        }

        if (!config.Api.ApiParameters.TryGetValue("DeviceQuery", out var deviceQuery) ||
            string.IsNullOrWhiteSpace(deviceQuery))
        {
            result.Messages.Add(new PluginValidationMessage
            {
                Severity = PluginValidationSeverity.Error,
                Code = "MISSING_DEVICE_QUERY",
                Message = $"{Name}: Api.ApiParameters['DeviceQuery'] is required.",
                Path = "Api.ApiParameters.DeviceQuery"
            });
        }

        if (!config.Api.SecretReferences.TryGetValue("ClientId", out var clientIdReference))
        {
            result.Messages.Add(new PluginValidationMessage
            {
                Severity = PluginValidationSeverity.Error,
                Code = "MISSING_CLIENT_ID_REFERENCE",
                Message = $"{Name}: Api.SecretReferences['ClientId'] is required.",
                Path = "Api.SecretReferences.ClientId"
            });
        }
        else
        {
            result.RequiredSecrets.Add(new RuntimeSecretRequirement
            {
                RuntimeKey = BuildApiRuntimeSecretKey("ClientId"),
                Required = true,
                Description = "CrowdStrike API client id.",
                Reference = clientIdReference
            });
        }

        if (!config.Api.SecretReferences.TryGetValue("ClientSecret", out var clientSecretReference))
        {
            result.Messages.Add(new PluginValidationMessage
            {
                Severity = PluginValidationSeverity.Error,
                Code = "MISSING_CLIENT_SECRET_REFERENCE",
                Message = $"{Name}: Api.SecretReferences['ClientSecret'] is required.",
                Path = "Api.SecretReferences.ClientSecret"
            });
        }
        else
        {
            result.RequiredSecrets.Add(new RuntimeSecretRequirement
            {
                RuntimeKey = BuildApiRuntimeSecretKey("ClientSecret"),
                Required = true,
                Description = "CrowdStrike API client secret.",
                Reference = clientSecretReference
            });
        }

        if (!result.HasErrors)
        {
            result.Messages.Add(new PluginValidationMessage
            {
                Severity = PluginValidationSeverity.Info,
                Code = "CONFIG_VALID",
                Message = $"{Name}: Configuration prepared successfully."
            });
        }

        return Task.FromResult(result);
    }

    private static string BuildApiRuntimeSecretKey(string secretName)
    {
        return $"Api:{secretName}";
    }

    
    
    public override async Task ExecuteAsync(
        DataSourceConfig config,
        IDataPipelineSink sink,
        CancellationToken cancellationToken = default)
    {
        await EnsureAuthenticatedAsync(config, cancellationToken);

        var deviceIds = await GetAllDeviceIdsAsync(config, cancellationToken);
        DataTable? structure = null;

        var chunkSize = config.Processing.ChunkSize;
        var deviceCount = deviceIds.Count;
        var collectedAtUtc = DateTime.UtcNow;

        for (int i = 0; i < deviceCount; i += chunkSize)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (DateTime.UtcNow > _tokenExpiration.AddSeconds(-3))
            {
                Logger.LogStatus($"{Name}: Refreshing authentication token", 1);
                await EnsureAuthenticatedAsync(config, cancellationToken);
            }

            var skip = i;
            var isFirstChunk = i == 0;
            var isLastChunk = i + chunkSize >= deviceCount;

            Logger.LogStatus(
                $"{Name}: Fetching device details chunk {i / chunkSize + 1} ({i + 1} to {Math.Min(i + chunkSize, deviceCount)} of {deviceCount})",
                1);
            List<JsonObject> details;
            try
            {
                var deviceIdChunk = deviceIds.Skip(skip).Take(chunkSize).ToList();
                details = await GetDeviceDetailsAsync(config, deviceIdChunk, cancellationToken);
            }
            catch (Exception ex)
            {
                Logger.LogError($"{Name}: Error retrieving device details for chunk starting at {i}", ex);
                throw;
            }

            if (details.Count == 0)
                continue;

            if (structure == null)
            {
                Logger.LogStatus($"{Name}: Building ingestion table structure from first chunk", 1);
                var firstArray = new JsonArray(details.Select(detail => detail.DeepClone()).ToArray());
                var tempTable = ConvertJsonToDataTable(firstArray, collectedAtUtc);
                structure = tempTable.Clone();
            }

            var dataTable = ConvertObjectsToDataTable(details, structure, collectedAtUtc);
            var transformedChunk = await TransformDataAsync(
                dataTable,
                config.Processing.FieldTransforms,
                cancellationToken);

            var batch = CreateBatch(
                config,
                datasetName: "CrowdStrikeDeviceData",
                data: transformedChunk,
                isFirstChunk: isFirstChunk,
                isLastChunk: isLastChunk,
                collectedAtUtc: collectedAtUtc);

            await sink.ProcessAsync(batch, cancellationToken);
        }
    }


    private async Task EnsureAuthenticatedAsync(DataSourceConfig config, CancellationToken cancellationToken)
    {
        if (_accessToken != null && DateTime.UtcNow < _tokenExpiration.AddSeconds(-3))
        {
            Logger.LogStatus($"{Name}: Using existing auth token", 1);
            return;
        }

        Logger.LogStatus($"{Name}: Requesting new auth token", 1);
        
        var clientId = config.RuntimeSecrets["Api:ClientId"];
        var secret = config.RuntimeSecrets["Api:ClientSecret"];
        
        var baseUrl = config.Api.BaseUrl;

        var authUrl = $"{baseUrl}/oauth2/token";

        var credentials = $"{clientId}:{secret}";
        var encodedCredentials = Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials));

        var request = new HttpRequestMessage(HttpMethod.Post, authUrl);
        request.Headers.Add("Authorization", $"Basic {encodedCredentials}");
        request.Content = new StringContent(
            "grant_type=client_credentials",
            Encoding.UTF8,
            "application/x-www-form-urlencoded");

        var response = await HttpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        var responseContent = await response.Content.ReadAsStringAsync(cancellationToken);
        var authResponse = JsonNode.Parse(responseContent)?.AsObject();

        _accessToken = authResponse?["access_token"]?.GetValue<string>();

        if (string.IsNullOrEmpty(_accessToken))
        {
            throw new InvalidOperationException("Failed to retrieve access token");
        }

        var tokenParts = _accessToken.Split('.');
        if (tokenParts.Length >= 2)
        {
            var payload = tokenParts[1].Replace('-', '+').Replace('_', '/');
            var paddedPayload = payload.PadRight((payload.Length + 3) / 4 * 4, '=');
            var payloadBytes = Convert.FromBase64String(paddedPayload);
            var payloadJson = Encoding.UTF8.GetString(payloadBytes);
            var payloadObj = JsonNode.Parse(payloadJson)?.AsObject();

            var exp = payloadObj?["exp"]?.GetValue<long>() ?? 0;
            _tokenExpiration = DateTimeOffset.FromUnixTimeSeconds(exp).UtcDateTime.AddMinutes(-5);
        }
        else
        {
            _tokenExpiration = DateTime.UtcNow.AddHours(1);
        }

        Logger.LogStatus($"{Name}: Auth token acquired, expires at {_tokenExpiration:yyyy-MM-dd HH:mm:ss} UTC", 1);
    }

    private async Task<List<string>> GetAllDeviceIdsAsync(DataSourceConfig config, CancellationToken cancellationToken)
    {
        Logger.LogStatus($"{Name}: Fetching device IDs from CrowdStrike API", 1);
        var deviceIds = new List<string>();
        var query = config.Api.ApiParameters["DeviceQuery"];
        var endpoint = $"{config.Api.BaseUrl}/devices/queries/devices-scroll/v1?filter={Uri.EscapeDataString(query)}";
        string? offset = null;

        do
        {
            var url = offset != null ? $"{endpoint}&offset={offset}" : endpoint;

            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("Authorization", $"Bearer {_accessToken}");

            var response = await HttpClient.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            var result = JsonNode.Parse(content)?.AsObject();

            if (result?["resources"] is JsonArray resources)
            {
                deviceIds.AddRange(resources
                    .Select(r => r?.GetValue<string>() ?? string.Empty)
                    .Where(id => !string.IsNullOrEmpty(id)));
            }

            var pagination = result?["meta"]?["pagination"]?.AsObject();
            var total = pagination?["total"]?.GetValue<int>() ?? 0;
            offset = pagination?["offset"]?.GetValue<string>();

            if (deviceIds.Count >= total || string.IsNullOrEmpty(offset))
                break;
        } while (true);
        Logger.LogStatus($"{Name}: Fetched {deviceIds.Count} device IDs from CrowdStrike API", 1);
        return deviceIds;
    }

    private async Task<List<JsonObject>> GetDeviceDetailsAsync(DataSourceConfig config, List<string> deviceIds,
        CancellationToken cancellationToken)
    {
        var endpoint = $"{config.Api.BaseUrl}/devices/entities/devices/v2";

        var requestBody = new { ids = deviceIds };
        var json = JsonSerializer.Serialize(requestBody);

        var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Add("Authorization", $"Bearer {_accessToken}");
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");

        var response = await HttpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        var result = JsonNode.Parse(content)?.AsObject();

        if (result?["resources"] is not JsonArray resources)
        {
            return [];
        }

        return resources
            .OfType<JsonObject>()
            .ToList();
    }
}