using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;

namespace Ingestor.Host.Services;

/// <summary>
/// Receives dataset batches from plugins and executes the SQL ingestion pipeline.
/// </summary>
public class SqlPipelineSink : IDataPipelineSink
{
    private readonly SqlBulkLoaderService _sqlLoader;
    private readonly IIngestionLogger _logger;
    private readonly IngestionResult _result;
    private readonly List<TruncationWarning> _allTruncations = [];

    public SqlPipelineSink(
        SqlBulkLoaderService sqlLoader,
        IIngestionLogger logger,
        IngestionResult result)
    {
        _sqlLoader = sqlLoader;
        _logger = logger;
        _result = result;
    }

    public async Task ProcessAsync(
        DatasetBatch batch,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (batch.Data.Rows.Count == 0)
        {
            _logger.LogStatus($"{batch.PluginName}.{batch.DatasetName}: Received empty batch", 3);
            //return;
        }

        var batchDataSource = $"{batch.PluginName}.{batch.DatasetName}";

        if (batch.IsFirstChunk)
        {
            await _sqlLoader.EnsureIngestionTableAsync(
                batch.Data,
                batch.IngestionTable,
                batch.RecreateIngestionTable,
                batch.TypeHints);
        }

        var ingestionTruncations = await _sqlLoader.BulkInsertAsync(
            batch.Data,
            batch.IngestionTable,
            batch is { IsFirstChunk: true, TruncateIngestion: true },
            batchDataSource);

        if (ingestionTruncations.Count != 0)
        {
            _allTruncations.AddRange(ingestionTruncations);
        }

        _result.RecordsFetched += batch.Data.Rows.Count;
        _result.RecordsInserted += batch.Data.Rows.Count;

        if (!batch.IsLastChunk)
        {
            return;
        }

        if (batch.ColumnMapping.Count != 0)
        {
            var stagingTruncations = await _sqlLoader.CopyToStagingAsync(
                batch.IngestionTable,
                batch.StagingTable,
                batch.ColumnMapping,
                batch.TruncateStaging,
                batchDataSource);

            if (stagingTruncations.Any())
            {
                _allTruncations.AddRange(stagingTruncations);
                _result.Warnings.Add(
                    $"{batch.PluginName}.{batch.DatasetName}: {stagingTruncations.Count} staging column(s) required truncation.");
            }
        }

        if (!string.IsNullOrWhiteSpace(batch.MergeStoredProcedure))
        {
            await _sqlLoader.ExecuteMergeAsync(batch.MergeStoredProcedure, batch.FinalTable);
        }

        _result.RecordsInFinalTable = await _logger.GetFinalRecordCountAsync(batch.FinalTable);
        _result.Truncations = _allTruncations;
    }
}