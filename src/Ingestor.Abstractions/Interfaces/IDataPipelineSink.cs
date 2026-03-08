using System.Threading;
using System.Threading.Tasks;
using Ingestor.Abstractions.Models;

namespace Ingestor.Abstractions.Interfaces;

public interface IDataPipelineSink
{
    Task ProcessAsync(
        DatasetBatch batch,
        CancellationToken cancellationToken = default);
}