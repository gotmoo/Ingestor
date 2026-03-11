using System.Text.Json;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;
using Ingestor.Core.Secrets;
using Ingestor.Host.Plugins;
using Ingestor.Host.Reporting;
using Ingestor.Host.Services;
using Microsoft.Extensions.Configuration;

Console.WriteLine("=== Data Ingestion Host ===");
Console.WriteLine($"Started: {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n");

try
{
    if (HasHelpSwitch(args))
    {
        PrintHelp();
        return 0;
    }

    var configuration = new ConfigurationBuilder()
        .SetBasePath(Directory.GetCurrentDirectory())
        .AddJsonFile("appsettings.json", optional: false)
        .AddJsonFile("secrets.json", optional: true)
        .Build();

    var sqlInstance = configuration["Database:SqlInstance"]
        ?? throw new InvalidOperationException("Database:SqlInstance not configured");

    var database = configuration["Database:Database"]
        ?? throw new InvalidOperationException("Database:Database not configured");

    var dataSourcesPath = configuration["DataSourcesConfigPath"] ?? "DataSources";
    var pluginsPath = configuration["PluginsPath"] ?? "Plugins";

    var requestId = ParseRequestId(args);
    var (hasDataSource, specificDataSource) = ParseDataSourceName(args);

    var logger = new IngestionLoggerService(sqlInstance, database, requestId);
    var sqlLoader = new SqlBulkLoaderService(sqlInstance, database, logger);

    var pluginCatalog = new PluginCatalog();
    var pluginLoader = new PluginLoader();
    
    var secretOptions = new SecretResolverOptions();
    configuration.GetSection("Secrets").Bind(secretOptions);
    
    var secretProviders = new List<ISecretProvider>
    {
        new JsonFileSecretProvider(Path.Combine(Directory.GetCurrentDirectory(), secretOptions.JsonFilePath)),
        new CyberArkSecretProvider(secretOptions.CyberArk)
    };

    ISecretResolver secretResolver = new SecretResolver(secretProviders);
    var factory = new PluginDataSourceFactory(
        pluginCatalog,
        pluginLoader,
        logger,
        secretResolver,
        pluginsPath);

    if (!hasDataSource)
    {
        ListAvailablePlugins(factory);
        Console.WriteLine();
        PrintUsage();

        return 0;
    }

    logger.LogStatus("Host initialized", 1, $"Request ID: {logger.RequestId}");

    if (string.IsNullOrWhiteSpace(specificDataSource))
    {
        
        logger.LogStatus(
            "Provided data source was empty",
            3,
            "The --source or -s switch was present but no datasource name was supplied.");
        Console.WriteLine();
        PrintUsage();
        return 1;
    }

    var config = LoadDataSourceConfig(dataSourcesPath, specificDataSource);
    if (config == null)
    {
        logger.LogStatus(
            $"No datasource config found for '{specificDataSource}'",
            3,
            $"Searched in '{dataSourcesPath}'.");

        Console.WriteLine();
        PrintUsage();
        return 1;
    }
    
    await ConfigSecretHydrator.HydrateAsync(config, secretResolver);
    
    Console.WriteLine($"Processing: {config.Name}");
    Console.WriteLine(new string('=', 60));

    IDataSourcePlugin plugin;
    try
    {
        plugin = factory.Create(config);
    }
    catch (Exception ex)
    {
        logger.LogError($"{config.Name}: Failed to load plugin", ex);
        Console.WriteLine();
        PrintUsage();
        return 1;
    }

    PluginPreparationResult preparationResult;
    try
    {
        preparationResult = await plugin.PrepareAsync(config);
        LogPreparationMessages(logger, config.Name, preparationResult);

        if (preparationResult.HasErrors)
        {
            logger.LogStatus(
                $"{config.Name}: Plugin preparation failed. Execution will not continue.",
                3);

            return 1;
        }

        await HydratePluginRuntimeSecretsAsync(config, preparationResult, secretResolver);
    }
    catch (Exception ex)
    {
        logger.LogError($"{config.Name}: Plugin preparation failed", ex);
        return 1;
    }

    var result = new IngestionResult
    {
        DataSourceName = config.Name,
        StartTime = DateTime.UtcNow
    };

    try
    {
        var sink = new SqlPipelineSink(sqlLoader, logger, result);

        await plugin.ExecuteAsync(config, sink);

        result.Success = true;
        result.EndTime = DateTime.UtcNow;
    }
    catch (Exception ex)
    {
        result.Success = false;
        result.EndTime = DateTime.UtcNow;
        result.Errors.Add($"{ex.GetType().Name}: {ex.Message}");
        logger.LogError($"{config.Name}: Execution failed", ex);
        Console.WriteLine();
        PrintUsage();
    }

    ResultWriter.PrintResult(result);
    ResultWriter.PrintSummary([result]);

    return result.Success ? 0 : 1;
}
catch (Exception ex)
{
    Console.WriteLine($"\n[FATAL ERROR] {ex.Message}");
    Console.WriteLine(ex.StackTrace);
    Console.WriteLine();
    PrintUsage();
    return 1;
}

static async Task HydratePluginRuntimeSecretsAsync(
    DataSourceConfig config,
    PluginPreparationResult preparationResult,
    ISecretResolver secretResolver,
    CancellationToken cancellationToken = default)
{
    ArgumentNullException.ThrowIfNull(config);
    ArgumentNullException.ThrowIfNull(preparationResult);
    ArgumentNullException.ThrowIfNull(secretResolver);

    foreach (var secretRequirement in preparationResult.RequiredSecrets)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var reference = secretRequirement.Reference;
        var request = new SecretRequest
        {
            Provider = reference.Provider,
            SourceName = reference.SourceName ?? config.Name,
            SecretName = reference.SecretName ?? secretRequirement.RuntimeKey,
            ObjectName = reference.ObjectName
        };

        var secretValue = await secretResolver.ResolveAsync(request, cancellationToken);

        if (string.IsNullOrWhiteSpace(secretValue))
        {
            if (secretRequirement.Required)
            {
                throw new InvalidOperationException(
                    $"Required runtime secret '{secretRequirement.RuntimeKey}' could not be resolved for datasource '{config.Name}'.");
            }

            continue;
        }

        config.RuntimeSecrets[secretRequirement.RuntimeKey] = secretValue;
    }
}

static void LogPreparationMessages(
    IIngestionLogger logger,
    string dataSourceName,
    PluginPreparationResult preparationResult)
{
    foreach (var message in preparationResult.Messages)
    {
        var fullMessage = string.IsNullOrWhiteSpace(message.Path)
            ? $"{dataSourceName}: {message.Message}"
            : $"{dataSourceName}: {message.Message} (Path: {message.Path})";

        switch (message.Severity)
        {
            case PluginValidationSeverity.Info:
                logger.LogStatus(fullMessage, 1, message.Code);
                break;

            case PluginValidationSeverity.Warning:
                logger.LogStatus(fullMessage, 2, message.Code);
                break;

            case PluginValidationSeverity.Error:
                logger.LogStatus(fullMessage, 3, message.Code);
                break;
        }
    }
}

static bool HasHelpSwitch(string[] args)
{
    return args.Any(a =>
        string.Equals(a, "-h", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(a, "--help", StringComparison.OrdinalIgnoreCase));
}

static Guid ParseRequestId(string[] args)
{
    var requestIdArg = args
        .FirstOrDefault(a => a.StartsWith("--request-id=", StringComparison.OrdinalIgnoreCase)
                          || a.StartsWith("-r=", StringComparison.OrdinalIgnoreCase))
        ?.Trim();

    if (requestIdArg != null)
    {
        var parts = requestIdArg.Split('=', 2);
        if (parts.Length == 2 && Guid.TryParse(parts[1].Trim(), out var guid))
        {
            return guid;
        }
    }

    return Guid.NewGuid();
}

static (bool HasDataSourceSwitch, string? DataSourceName) ParseDataSourceName(string[] args)
{
    var sourceArg = args
        .FirstOrDefault(a => a.StartsWith("--source=", StringComparison.OrdinalIgnoreCase)
                          || a.StartsWith("-s=", StringComparison.OrdinalIgnoreCase))
        ?.Trim();

    if (sourceArg == null)
    {
        return (false, null);
    }

    var parts = sourceArg.Split('=', 2);
    var value = parts.Length == 2 ? parts[1].Trim() : null;

    return (true, value);
}

static DataSourceConfig? LoadDataSourceConfig(string path, string sourceName)
{
    if (!Directory.Exists(path))
    {
        Console.WriteLine($"Data sources directory not found: {path}");
        return null;
    }

    var file = Directory
        .GetFiles(path, "*.json")
        .FirstOrDefault(f =>
            string.Equals(
                Path.GetFileNameWithoutExtension(f),
                sourceName,
                StringComparison.OrdinalIgnoreCase));

    if (file == null)
    {
        return null;
    }

    var json = File.ReadAllText(file);
    var options = new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true
    };

    return JsonSerializer.Deserialize<DataSourceConfig>(json, options);
}

static void ListAvailablePlugins(PluginDataSourceFactory factory)
{
    var plugins = factory.GetAvailablePlugins();

    Console.WriteLine("Available plugins:\n");

    if (!plugins.Any())
    {
        Console.WriteLine("  No plugin DLLs found.");
        return;
    }

    foreach (var plugin in plugins)
    {
        Console.WriteLine($"  - {plugin.DisplayName}");
        Console.WriteLine($"    File: {plugin.AssemblyPath}");
        Console.WriteLine($"    Modified: {plugin.Modified:yyyy-MM-dd HH:mm:ss}");
        Console.WriteLine($"    Status: {plugin.Status}");

        if (!string.IsNullOrWhiteSpace(plugin.TypeName))
        {
            Console.WriteLine($"    Type: {plugin.TypeName}");
        }

        Console.WriteLine();
    }
}

static void PrintUsage()
{
    Console.WriteLine("Usage:");
    Console.WriteLine("  Ingestor.Host.exe --source=<DataSourceName> [--request-id=<Guid>]");
    Console.WriteLine("  Ingestor.Host.exe -s=<DataSourceName> [-r=<Guid>]");
    Console.WriteLine("  Ingestor.Host.exe --help");
    Console.WriteLine("  Ingestor.Host.exe -h");
    Console.WriteLine();
}

static void PrintHelp()
{
    PrintUsage();
    Console.WriteLine("Behavior:");
    Console.WriteLine("  - No --source supplied: list available plugins and exit.");
    Console.WriteLine("  - --source supplied: load matching datasource config and execute its plugin.");
    Console.WriteLine();
    Console.WriteLine("Examples:");
    Console.WriteLine("  Ingestor.Host.exe --source=CrowdStrikeLocal");
    Console.WriteLine("  Ingestor.Host.exe --source=CrowdStrikeLocal --request-id=<GUID>");
    Console.WriteLine();
}