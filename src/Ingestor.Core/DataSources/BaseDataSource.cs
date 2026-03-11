using System.Buffers;
using System.Data;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;

namespace Ingestor.Core.DataSources;

/// <summary>
/// Base class for data source plugins, providing common HTTP, JSON and transformation helpers.
/// </summary>
public abstract class BaseDataSource : IDataSourcePlugin, IDisposable
{
    protected readonly IIngestionLogger Logger;
    protected readonly HttpClient HttpClient;

    public abstract string Name { get; }
    public abstract PluginManifest Manifest { get; }

    protected BaseDataSource(IIngestionLogger logger, ApiConfig apiConfig)
    {
        Logger = logger;
        HttpClient = CreateHttpClient(apiConfig);
    }

    public virtual Task<PluginPreparationResult> PrepareAsync(
        DataSourceConfig config,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(new PluginPreparationResult());
    }

    public abstract Task ExecuteAsync(
        DataSourceConfig config,
        IDataPipelineSink sink,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Apply configured field transformations to a DataTable.
    /// </summary>
    protected virtual Task<DataTable> TransformDataAsync(
        DataTable data,
        IReadOnlyDictionary<string, FieldTransformConfig> fieldTransforms,
        CancellationToken cancellationToken = default)
    {
        Logger.LogStatus($"{Name}: Applying field transformations", 1);

        foreach (var transform in fieldTransforms)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var columnName = transform.Key;
            var transformConfig = transform.Value;

            if (!data.Columns.Contains(columnName))
                continue;

            foreach (DataRow row in data.Rows)
            {
                var value = row[columnName];

                row[columnName] = transformConfig.Type switch
                {
                    "Join" => TransformJoin(value, transformConfig.Delimiter ?? ";"),
                    "Reverse" => TransformReverse(value, transformConfig.Delimiter ?? ";"),
                    "JsonJoin" => FastJsonJoin(value, transformConfig.Delimiter ?? ";"),
                    "JsonReverseJoin" => FastJsonReverseJoin(value, transformConfig.Delimiter ?? ";"),
                    "JsonPropertyPick" => ExtractJsonAttributes(value, transformConfig.Properties, ";"),
                    _ => value
                };
            }
        }

        return Task.FromResult(data);
    }

    /// <summary>
    /// Convert array/collection values to a delimited string.
    /// </summary>
    protected string TransformJoin(object value, string delimiter)
    {
        if (value == null || value == DBNull.Value)
            return string.Empty;

        if (value is JsonArray jsonArray)
            return string.Join(delimiter, jsonArray.Select(JsonNodeToString));

        if (value is IEnumerable<object> enumerable)
            return string.Join(delimiter, enumerable);

        return value.ToString() ?? string.Empty;
    }

    /// <summary>
    /// Reverse array/collection values and join with a delimiter.
    /// </summary>
    protected string TransformReverse(object value, string delimiter)
    {
        if (value == null || value == DBNull.Value)
            return string.Empty;

        if (value is JsonArray jsonArray)
        {
            var items = jsonArray.Select(JsonNodeToString).Reverse();
            return string.Join(delimiter, items);
        }

        if (value is IEnumerable<object> enumerable)
        {
            var items = enumerable.Reverse();
            return string.Join(delimiter, items);
        }

        return value.ToString() ?? string.Empty;
    }

    private static string FastJsonJoin(object? dbValue, string delimiter = ";")
    {
        // 1. Handle Database Nulls or null objects immediately
        if (dbValue == null || dbValue == DBNull.Value) return string.Empty;

        // 2. Convert the object to a string (DataTable values are usually strings or DBNull)
        string json = dbValue.ToString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(json) || !json.StartsWith("[")) return json;

        // 3. Use a Span for high-speed parsing without extra allocations
        ReadOnlySpan<char> source = json.AsSpan();

        // Rent a buffer from the pool to avoid "Newing up" a StringBuilder every row
        char[] buffer = ArrayPool<char>.Shared.Rent(source.Length);
        int pos = 0;

        try
        {
            // Utf8JsonReader is the fastest way to handle escapes like \" or \\
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.String)
                {
                    // GetString() automatically handles unescaping for you
                    string? value = reader.GetString();
                    if (string.IsNullOrEmpty(value)) continue;

                    // Add delimiter if this isn't the first item we've added
                    if (pos > 0)
                    {
                        foreach (char c in delimiter) buffer[pos++] = c;
                    }

                    // Copy the unescaped string into our rented buffer
                    value.AsSpan().CopyTo(buffer.AsSpan(pos));
                    pos += value.Length;
                }
            }

            // Create the final string from the buffer we filled
            return new string(buffer, 0, pos);
        }
        catch
        {
            // If the JSON is malformed, return the original string as a fallback
            return json;
        }
        finally
        {
            // Important: Return the memory to the pool for the next row to use
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    private static string FastJsonReverseJoin(object? dbValue, string delimiter = ";")
    {
        if (dbValue == null || dbValue == DBNull.Value) return string.Empty;

        string json = dbValue.ToString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(json) || !json.StartsWith("[")) return json;

        // 1. First pass: Collect the strings into a rented array to avoid List<string> allocations
        // We'll rent an array of 16 strings; if your arrays are usually larger, increase this.
        string[] items = ArrayPool<string>.Shared.Rent(16);
        int count = 0;

        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.String)
                {
                    // Ensure we don't exceed our rented array size
                    if (count >= items.Length) break;

                    items[count++] = reader.GetString() ?? string.Empty;
                }
            }

            if (count == 0) return string.Empty;

            // 2. Second pass: Build the string in reverse order
            var sb = new StringBuilder();
            for (int i = count - 1; i >= 0; i--)
            {
                sb.Append(items[i]);
                if (i > 0) sb.Append(delimiter);
            }

            return sb.ToString();
        }
        finally
        {
            // 3. Cleanup: Clear the references so the strings can be GC'd, then return the array
            Array.Clear(items, 0, count);
            ArrayPool<string>.Shared.Return(items);
        }
    }

    private static string ExtractJsonAttributes(object? dbValue, HashSet<string> targets, string delimiter = ";")
    {
        if (dbValue == null || dbValue == DBNull.Value) return string.Empty;

        string json = dbValue.ToString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(json)) return string.Empty;

        var sb = new StringBuilder();
        // Convert string to bytes for the reader
        ReadOnlySpan<byte> data = Encoding.UTF8.GetBytes(json);
        var reader = new Utf8JsonReader(data);

        string? currentKey = null;

        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName:
                    // Capture the property name
                    currentKey = reader.GetString();
                    break;

                case JsonTokenType.String:
                case JsonTokenType.Number:
                case JsonTokenType.True:
                case JsonTokenType.False:
                    // Only process if the currentKey is in our HashSet
                    if (currentKey != null && targets.Contains(currentKey))
                    {
                        if (sb.Length > 0) sb.Append(delimiter);

                        sb.Append(currentKey).Append('=');

                        // Extract value based on type
                        if (reader.TokenType == JsonTokenType.String)
                            sb.Append(reader.GetString());
                        else if (reader.TokenType == JsonTokenType.Number)
                            sb.Append(reader.GetDouble());
                        else
                            sb.Append(reader.GetBoolean().ToString().ToLower());
                    }

                    // Reset key after consuming the value
                    currentKey = null;
                    break;

                case JsonTokenType.StartArray:
                    // If we hit an array (like the outer [ or the inner rule_groups), 
                    // we only want to skip it if it's NOT a target we are looking for.
                    if (currentKey != null && !targets.Contains(currentKey))
                    {
                        reader.TrySkip();
                        currentKey = null;
                    }

                    break;

                case JsonTokenType.StartObject:
                    // Just let the reader enter the object to find PropertyNames
                    break;
            }
        }

        return sb.ToString();
    }

    private static bool IsTarget(string key, ReadOnlySpan<string> targets)
    {
        foreach (var target in targets)
        {
            if (key == target) return true;
        }

        return false;
    }

    /// <summary>
    /// Convert a sequence of JsonObject rows into a DataTable using an existing template.
    /// </summary>
    protected DataTable ConvertObjectsToDataTable(
        IEnumerable<JsonObject> objects,
        DataTable template,
        DateTime? collectedAtUtc = null)
    {
        var table = template.Clone();

        foreach (var obj in objects)
        {
            var row = table.NewRow();

            if (collectedAtUtc.HasValue && table.Columns.Contains("CollectedAt"))
            {
                row["CollectedAt"] = collectedAtUtc.Value;
            }

            foreach (var prop in obj)
            {
                if (table.Columns.Contains(prop.Key))
                {
                    row[prop.Key] = ConvertJsonValue(prop.Value);
                }
            }

            table.Rows.Add(row);
        }

        return table;
    }

    /// <summary>
    /// Convert a JsonArray to a DataTable, inferring schema from the first object.
    /// </summary>
    protected DataTable ConvertJsonToDataTable(JsonArray jsonArray, DateTime? collectedAtUtc = null)
    {
        var table = new DataTable();

        if (jsonArray.Count == 0)
            return table;

        if (collectedAtUtc.HasValue)
        {
            table.Columns.Add("CollectedAt", typeof(DateTime));
        }

        var firstItem = jsonArray[0] as JsonObject;
        if (firstItem != null)
        {
            foreach (var prop in firstItem)
            {
                var columnType = InferColumnType(prop.Value);
                table.Columns.Add(prop.Key, columnType);
            }
        }

        foreach (var node in jsonArray)
        {
            if (node is not JsonObject item)
                continue;

            var row = table.NewRow();

            if (collectedAtUtc.HasValue)
            {
                row["CollectedAt"] = collectedAtUtc.Value;
            }

            foreach (var prop in item)
            {
                if (table.Columns.Contains(prop.Key))
                {
                    row[prop.Key] = ConvertJsonValue(prop.Value);
                }
            }

            table.Rows.Add(row);
        }

        return table;
    }

    /// <summary>
    /// Create a DatasetBatch with the common SQL and processing settings from the source config.
    /// </summary>
    protected DatasetBatch CreateBatch(
        DataSourceConfig config,
        string datasetName,
        DataTable data,
        bool isFirstChunk,
        bool isLastChunk,
        DateTime? collectedAtUtc = null)
    {
        return new DatasetBatch
        {
            PluginName = Name,
            DatasetName = datasetName,
            Data = data,
            IngestionTable = config.Sql.IngestionTable,
            StagingTable = config.Sql.StagingTable,
            FinalTable = config.Sql.FinalTable,
            MergeStoredProcedure = config.Sql.MergeStoredProcedure,
            TruncateIngestion = config.Sql.TruncateIngestion,
            TruncateStaging = config.Sql.TruncateStaging,
            RecreateIngestionTable = config.Sql.RecreateIngestionTable,
            ColumnMapping = new Dictionary<string, string>(config.Sql.ColumnMapping, StringComparer.OrdinalIgnoreCase),
            TypeHints = new Dictionary<string, string>(config.Processing.TypeHints, StringComparer.OrdinalIgnoreCase),
            FieldTransforms = new Dictionary<string, FieldTransformConfig>(config.Processing.FieldTransforms,
                StringComparer.OrdinalIgnoreCase),
            IsFirstChunk = isFirstChunk,
            IsLastChunk = isLastChunk,
            CollectedAtUtc = collectedAtUtc
        };
    }

    private static HttpClient CreateHttpClient(ApiConfig apiConfig)
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };

        if (apiConfig.Proxy?.Enabled == true)
        {
            handler.Proxy = new WebProxy(apiConfig.Proxy.Url)
            {
                UseDefaultCredentials = apiConfig.Proxy.UseDefaultCredentials
            };
        }

        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(apiConfig.TimeoutSeconds)
        };

        client.DefaultRequestHeaders.Add("Accept", "application/json");

        return client;
    }

    private static Type InferColumnType(JsonNode? token)
    {
        if (token is null)
            return typeof(string);

        if (token is JsonArray || token is JsonObject)
            return typeof(string);

        if (token is not JsonValue value)
            return typeof(string);

        if (value.TryGetValue<long>(out _))
            return typeof(long);

        if (value.TryGetValue<decimal>(out _))
            return typeof(decimal);

        if (value.TryGetValue<bool>(out _))
            return typeof(bool);

        if (value.TryGetValue<DateTime>(out _))
            return typeof(DateTime);

        if (value.TryGetValue<Guid>(out _))
            return typeof(Guid);

        return typeof(string);
    }

    private static object ConvertJsonValue(JsonNode? token)
    {
        if (token is null)
            return DBNull.Value;

        if (token is JsonArray || token is JsonObject)
            return token.ToJsonString();

        if (token is JsonValue value)
        {
            if (value.TryGetValue<long>(out var longValue))
                return longValue;

            if (value.TryGetValue<decimal>(out var decimalValue))
                return decimalValue;

            if (value.TryGetValue<bool>(out var boolValue))
                return boolValue;

            if (value.TryGetValue<DateTime>(out var dateTimeValue))
                return dateTimeValue;

            if (value.TryGetValue<Guid>(out var guidValue))
                return guidValue;

            if (value.TryGetValue<string>(out var stringValue))
                return stringValue ?? string.Empty;
        }

        return token.ToJsonString();
    }

    private static string JsonNodeToString(JsonNode? node)
    {
        if (node is null)
            return string.Empty;

        if (node is JsonValue value && value.TryGetValue<string>(out var stringValue))
            return stringValue ?? string.Empty;

        return node.ToJsonString();
    }

    public virtual void Dispose()
    {
        HttpClient.Dispose();
    }
}