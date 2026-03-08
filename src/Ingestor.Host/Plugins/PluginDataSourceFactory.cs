using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;

namespace Ingestor.Host.Plugins;

public class PluginDataSourceFactory
{
    private readonly PluginCatalog _catalog;
    private readonly PluginLoader _loader;
    private readonly IIngestionLogger _logger;
    private readonly ISecretResolver _secretResolver;
    private readonly string _pluginsPath;

    public PluginDataSourceFactory(
        PluginCatalog catalog,
        PluginLoader loader,
        IIngestionLogger logger,
        ISecretResolver secretResolver,
        string pluginsPath)
    {
        _catalog = catalog;
        _loader = loader;
        _logger = logger;
        _secretResolver = secretResolver;
        _pluginsPath = pluginsPath;
    }

    public IReadOnlyList<PluginDescriptor> GetAvailablePlugins()
    {
        return _catalog.Discover(_pluginsPath);
    }

    public IDataSourcePlugin Create(DataSourceConfig config)
    {
        var plugins = _catalog.Discover(_pluginsPath);

        var match = plugins.FirstOrDefault(p =>
            string.Equals(p.PluginName, config.Name, StringComparison.OrdinalIgnoreCase));

        if (match == null)
        {
            throw new InvalidOperationException(
                $"No plugin DLL found for datasource '{config.Name}' in '{_pluginsPath}'.");
        }

        return _loader.Load(match.AssemblyPath, match.PluginName, _logger, config);
    }
}