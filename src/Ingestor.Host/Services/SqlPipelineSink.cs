using System.Data;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;

namespace Ingestor.Host.Services;

/// <summary>
/// Receives dataset batches from plugins and executes the SQL ingestion pipeline.
/// </summary>
public class SqlPipelineSink : IDataPipelineSink, IDataPipelineOperations
{
    private const string IngestedAtUtcColumnName = "IngestedAtUtc";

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

        EnsureIngestedAtUtc(batch);

        if (batch.Data.Rows.Count == 0)
        {
            _logger.LogStatus($"{batch.PluginName}.{batch.DatasetName}: Received empty batch", 3);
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
        _result.Truncations = _allTruncations;
    }

    public async Task TruncateStagingAsync(
        StagingTruncationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.StagingTable))
        {
            throw new InvalidOperationException("StagingTable is required.");
        }

        _logger.LogStatus(
            $"{request.PluginName}.{request.DatasetName}: Truncating staging table {request.StagingTable}",
            1);

        await _sqlLoader.TruncateTableAsync(request.StagingTable);
    }

    public async Task ProjectToStagingAsync(
        PipelineProjectionRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.StagingTable))
        {
            _logger.LogStatus($"{request.PluginName}.{request.DatasetName}: No staging table set, skipping", 1);
            return;
        }

        if (string.IsNullOrWhiteSpace(request.IngestionTable))
        {
            throw new InvalidOperationException("IngestionTable is required for staging projection.");
        }

        if (request.Projections.Count == 0)
        {
            throw new InvalidOperationException("At least one projection set is required.");
        }

        if (!request.Projections.TryGetValue(request.IngestionTable, out var projections) &&
            !request.Projections.TryGetValue("default", out projections))
        {
            throw new InvalidOperationException(
                $"No staging projections were found for ingestion table '{request.IngestionTable}' and no 'default' projection is defined.");
        }

        if (projections.Count == 0)
        {
            throw new InvalidOperationException(
                $"Staging projection list for ingestion table '{request.IngestionTable}' is empty.");
        }

        var dataSource = $"{request.PluginName}.{request.DatasetName}";

        var stagingTruncations = await _sqlLoader.CopyToStagingAsync(
            request.IngestionTable,
            request.StagingTable,
            projections,
            truncateTarget: false,
            dataSource: dataSource);

        if (stagingTruncations.Count != 0)
        {
            _allTruncations.AddRange(stagingTruncations);
            _result.Warnings.Add(
                $"{dataSource}: {stagingTruncations.Count} staging column(s) required truncation.");
        }

        _result.Truncations = _allTruncations;
    }

    public async Task MergeAsync(
        PipelineMergeRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.MergeStoredProcedure))
        {
            throw new InvalidOperationException("MergeStoredProcedure is required.");
        }

        var affectedRows = await _sqlLoader.ExecuteMergeAsync(
            request.MergeStoredProcedure,
            request.FinalTable);

        _logger.LogStatus(
            $"{request.PluginName}.{request.DatasetName}: Merge procedure '{request.MergeStoredProcedure}' affected {affectedRows:N0} row(s)",
            1);

        _result.RecordsInFinalTable = await _logger.GetFinalRecordCountAsync(request.FinalTable);
    }

    public async Task ExecuteProcedureAsync(
        PipelineRunProcedure request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.ProcedureName))
        {
            throw new InvalidOperationException("ProcedureName is required.");
        }

        _logger.LogStatus(
            $"{request.PluginName}.{request.DatasetName}: Executing procedure [{request.SchemaName}].[{request.ProcedureName}]",
            1);

        var affectedRows = await _sqlLoader.ExecuteProcedureAsync(
            request.SchemaName,
            request.ProcedureName,
            request.CommandTimeoutSeconds,
            cancellationToken);

        _logger.LogStatus(
            $"{request.PluginName}.{request.DatasetName}: Procedure '{request.ProcedureName}' affected {affectedRows:N0} row(s)",
            1);
    }

    public async Task<IReadOnlyList<T>> QueryProcedureAsync<T>(
        PipelineQueryProcedure request,
        Func<IDataRecord, T> map,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(map);

        if (string.IsNullOrWhiteSpace(request.ProcedureName))
        {
            throw new InvalidOperationException("ProcedureName is required.");
        }

        _logger.LogStatus(
            $"{request.PluginName}.{request.DatasetName}: Querying procedure [{request.SchemaName}].[{request.ProcedureName}]",
            1);

        var results = await _sqlLoader.QueryProcedureAsync(
            request.SchemaName,
            request.ProcedureName,
            map,
            request.CommandTimeoutSeconds,
            cancellationToken);

        _logger.LogStatus(
            $"{request.PluginName}.{request.DatasetName}: Procedure '{request.ProcedureName}' returned {results.Count:N0} row(s)",
            1);

        return results;
    }
    public async Task UpdateRowsAsync(
        PipelineUpdateRowsRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.TargetTable))
        {
            throw new InvalidOperationException("TargetTable is required.");
        }

        var updatedRows = await _sqlLoader.UpdateRowsAsync(
            request.TargetTable,
            request.Data,
            request.MatchColumns,
            request.UpdateColumns,
            request.CommandTimeoutSeconds,
            cancellationToken);

        _logger.LogStatus(
            $"{request.PluginName}.{request.DatasetName}: Updated {updatedRows:N0} row(s) in {request.TargetTable}",
            1);
    }

    private static void EnsureIngestedAtUtc(DatasetBatch batch)
    {
        if (!batch.Data.Columns.Contains(IngestedAtUtcColumnName))
        {
            batch.Data.Columns.Add(IngestedAtUtcColumnName, typeof(DateTime));
        }
        
        batch.IngestedAtUtc ??= DateTime.UtcNow;
        var ingestedAtUtc = batch.IngestedAtUtc.Value;

        foreach (DataRow row in batch.Data.Rows)
        {
            if (row.IsNull(IngestedAtUtcColumnName))
            {
                row[IngestedAtUtcColumnName] = ingestedAtUtc;
            }
        }
    }
}