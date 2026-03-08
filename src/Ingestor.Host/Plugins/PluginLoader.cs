using System.Reflection;
using Ingestor.Abstractions.Attributes;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;

namespace Ingestor.Host.Plugins;

public class PluginLoader
{
    public IDataSourcePlugin Load(
        string assemblyPath,
        string pluginName,
        IIngestionLogger logger,
        DataSourceConfig config)
    {
        if (!File.Exists(assemblyPath))
        {
            throw new FileNotFoundException("Plugin assembly not found.", assemblyPath);
        }

        var assembly = Assembly.LoadFrom(assemblyPath);

        var pluginType = assembly
            .GetTypes()
            .FirstOrDefault(t =>
                t is { IsAbstract: false, IsInterface: false } &&
                typeof(IDataSourcePlugin).IsAssignableFrom(t) &&
                string.Equals(
                    t.GetCustomAttribute<DataSourcePluginAttribute>()?.Name,
                    pluginName,
                    StringComparison.OrdinalIgnoreCase));

        if (pluginType == null)
        {
            throw new InvalidOperationException(
                $"No {nameof(IDataSourcePlugin)} implementation with plugin name '{pluginName}' was found in '{assemblyPath}'.");
        }

        var instance =
            Activator.CreateInstance(pluginType, logger, config.Api);

        return instance as IDataSourcePlugin
               ?? throw new InvalidOperationException(
                   $"Unable to create plugin instance for '{pluginType.FullName}'.");
    }
}