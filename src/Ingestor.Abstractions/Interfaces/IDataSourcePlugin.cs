using System.Threading;
using System.Threading.Tasks;
using Ingestor.Abstractions.Models;

namespace Ingestor.Abstractions.Interfaces;

public interface IDataSourcePlugin
{
    string Name { get; }
    PluginManifest Manifest { get; }

    Task<PluginPreparationResult> PrepareAsync(
        DataSourceConfig config,
        CancellationToken cancellationToken = default);
    Task ExecuteAsync(
        DataSourceConfig config,
        IDataPipelineSink sink,
        CancellationToken cancellationToken = default);
}