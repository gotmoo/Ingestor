using System.Data;
using System.IO;
using System.Text.Json.Nodes;
using Ingestor.Abstractions.Attributes;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;
using Ingestor.Core.DataSources;

namespace Ingestor.Plugin.JsonFile;


[DataSourcePlugin("JsonFile")]
public class JsonFilePlugin : BaseDataSource
{
    public JsonFilePlugin(IIngestionLogger logger, ApiConfig apiConfig) : base(logger, apiConfig)
    {
    }

    public override string Name  => "JsonFile";
    public override PluginManifest Manifest => new()
    {
        Name = "JsonFile",
        Product = "JsonFile",
        Frequency = "OnDemand",
        Description = "Loads the contents of a JSON file specified in the config file."
    };

      public override async Task ExecuteAsync(DataSourceConfig config, IDataPipelineSink sink, CancellationToken cancellationToken = default)
    {
        var jsonFile = config.PluginParameters["FilePath"];
        DataTable? structure = null;
        var content = await File.ReadAllTextAsync(jsonFile, cancellationToken);
        var result = JsonNode.Parse(content)?.AsArray();
        var collectedAtUtc = DateTime.UtcNow;

        var resources = result as JsonArray;
        if (resources == null)
        {
            return;
        }

        var resourceList = resources
            .OfType<JsonObject>()
            .ToList();
        if (structure == null)
        {
            Logger.LogStatus($"{Name}: Building ingestion table structure from first chunk", 1);
            var firstArray = new JsonArray(resourceList.Select(detail => detail.DeepClone()).ToArray());
            var tempTable = ConvertJsonToDataTable(firstArray, collectedAtUtc);
            structure = tempTable.Clone();
        }
        
        var dataTable = ConvertObjectsToDataTable(resourceList, structure, collectedAtUtc);
        var transformedChunk = await TransformDataAsync(
            dataTable,
            config.Processing.FieldTransforms,
            cancellationToken);

        var batch = CreateBatch(
            config,
            datasetName: "JsonFileTest",
            data: transformedChunk,
            isFirstChunk: true,
            isLastChunk: true,
            collectedAtUtc: collectedAtUtc);

        await sink.ProcessAsync(batch, cancellationToken);
    }
}