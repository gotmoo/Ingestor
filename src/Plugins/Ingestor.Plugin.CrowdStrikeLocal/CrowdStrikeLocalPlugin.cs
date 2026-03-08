using System.Data;
using System.Text.Json.Nodes;
using Ingestor.Abstractions.Attributes;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;
using Ingestor.Core.DataSources;

namespace Ingestor.Plugin.CrowdStrikeLocal;

/// <summary>
/// Plugin for collecting CrowdStrike detail data from the local sample API.
/// </summary>
[DataSourcePlugin("CrowdStrikeLocal")]
public class CrowdStrikeLocalPlugin : BaseDataSource
{
    public override string Name => "CrowdStrikeLocal";

    public override PluginManifest Manifest => new()
    {
        Name = "CrowdStrikeLocal",
        Product = "CrowdStrike",
        Frequency = "OnDemand",
        Description = "Collects CrowdStrike detail data from the local sample API."
    };

    public CrowdStrikeLocalPlugin(IIngestionLogger logger, ApiConfig apiConfig)
        : base(logger, apiConfig)
    {
    }

    public override async Task ExecuteAsync(
        DataSourceConfig config,
        IDataPipelineSink sink,
        CancellationToken cancellationToken = default)
    {
        Logger.LogStatus($"{Name}: Starting chunked data fetch", 1);

        DataTable? structure = null;

        var chunkSize = config.Processing.ChunkSize;
        var deviceCount = 180000;
        var collectedAtUtc = DateTime.UtcNow;

        for (int i = 0; i < deviceCount; i += chunkSize)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var skip = i;
            var isFirstChunk = i == 0;
            var isLastChunk = i + chunkSize >= deviceCount;

            Logger.LogStatus(
                $"{Name}: Fetching device details chunk {i / chunkSize + 1} ({i + 1} to {Math.Min(i + chunkSize, deviceCount)} of {deviceCount})",
                1);

            List<JsonObject> details;
            try
            {
                details = await GetDeviceDetailsAsync(config, skip, chunkSize, cancellationToken);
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
                datasetName: "CrowdStrikeDetail",
                data: transformedChunk,
                isFirstChunk: isFirstChunk,
                isLastChunk: isLastChunk,
                collectedAtUtc: collectedAtUtc);

            await sink.ProcessAsync(batch, cancellationToken);
        }
    }

    private async Task<List<JsonObject>> GetDeviceDetailsAsync(
        DataSourceConfig config,
        int skip,
        int chunkSize,
        CancellationToken cancellationToken)
    {
        var endpoint = $"{config.Api.BaseUrl}/GetCrowdStrikeDetail?limit={chunkSize}&offset={skip}";

        var request = new HttpRequestMessage(HttpMethod.Get, endpoint);

        var response = await HttpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        var result = JsonNode.Parse(content)?.AsObject();

        var resources = result?["resources"] as JsonArray;
        if (resources == null)
        {
            return [];
        }

        return resources
            .OfType<JsonObject>()
            .ToList();
    }
}