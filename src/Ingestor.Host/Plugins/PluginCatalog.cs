using System.Reflection;
using Ingestor.Abstractions.Attributes;
using Ingestor.Abstractions.Interfaces;

namespace Ingestor.Host.Plugins;

public class PluginCatalog
{
    public IReadOnlyList<PluginDescriptor> Discover(string pluginsPath)
    {
        if (!Directory.Exists(pluginsPath))
        {
            return [];
        }

        var descriptors = new List<PluginDescriptor>();

        foreach (var dllPath in Directory.GetFiles(pluginsPath, "*.dll", SearchOption.AllDirectories))
        {
            try
            {
                var assembly = Assembly.LoadFrom(dllPath);

                var pluginType = assembly
                    .GetTypes()
                    .FirstOrDefault(t =>
                        t is { IsAbstract: false, IsInterface: false } &&
                        typeof(IDataSourcePlugin).IsAssignableFrom(t));

                var fileInfo = new FileInfo(dllPath);

                if (pluginType == null)
                {
                    // descriptors.Add(new PluginDescriptor
                    // {
                    //     DisplayName = Path.GetFileNameWithoutExtension(dllPath),
                    //     PluginName = string.Empty,
                    //     AssemblyPath = dllPath,
                    //     Modified = fileInfo.LastWriteTime,
                    //     TypeName = null,
                    //     Status = "No IDataSourcePlugin implementation found"
                    // });

                    continue;
                }

                var attribute = pluginType.GetCustomAttribute<DataSourcePluginAttribute>();

                descriptors.Add(new PluginDescriptor
                {
                    DisplayName = attribute?.Name ?? pluginType.Name,
                    PluginName = attribute?.Name ?? string.Empty,
                    AssemblyPath = dllPath,
                    Modified = fileInfo.LastWriteTime,
                    TypeName = pluginType.FullName,
                    Status = attribute == null
                        ? "Missing DataSourcePluginAttribute"
                        : "Ready"
                });
            }
            catch (Exception ex)
            {
                var fileInfo = new FileInfo(dllPath);

                descriptors.Add(new PluginDescriptor
                {
                    DisplayName = Path.GetFileNameWithoutExtension(dllPath),
                    PluginName = string.Empty,
                    AssemblyPath = dllPath,
                    Modified = fileInfo.LastWriteTime,
                    TypeName = null,
                    Status = $"Load failed: {ex.GetType().Name}"
                });
            }
        }

        return descriptors
            .OrderBy(p => p.DisplayName)
            .ToList();
    }
}