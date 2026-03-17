using System.Data;
using Ingestor.Abstractions.Models;

namespace Ingestor.Abstractions.Interfaces;

/// <summary>
/// Defines pipeline-level SQL operations that are not tied to a single ingestion batch.
/// </summary>
public interface IDataPipelineOperations
{
    Task TruncateStagingAsync(
        StagingTruncationRequest request,
        CancellationToken cancellationToken = default);

    Task ProjectToStagingAsync(
        PipelineProjectionRequest request,
        CancellationToken cancellationToken = default);

    Task MergeAsync(
        PipelineMergeRequest request,
        CancellationToken cancellationToken = default);
    Task ExecuteProcedureAsync(
        PipelineRunProcedure request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<T>> QueryProcedureAsync<T>(
        PipelineQueryProcedure request,
        Func<IDataRecord, T> map,
        CancellationToken cancellationToken = default);
    
    Task UpdateRowsAsync(
        PipelineUpdateRowsRequest request,
        CancellationToken cancellationToken = default);
}