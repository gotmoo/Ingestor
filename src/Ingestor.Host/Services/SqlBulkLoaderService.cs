using System.Data;
using System.Text;
using System.Text.RegularExpressions;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;
using Microsoft.Data.SqlClient;

namespace Ingestor.Host.Services;

/// <summary>
/// Handles all SQL operations: table creation, bulk copy, column mapping, and stored proc execution.
/// </summary>
public class SqlBulkLoaderService
{
    private readonly string _connectionString;
    private readonly IIngestionLogger _logger;

    public SqlBulkLoaderService(string connectionString, IIngestionLogger logger)
    {
        _connectionString = connectionString;
        _logger = logger;
    }

    public async Task EnsureIngestionTableAsync(DataTable data, string tableName, bool recreate,
        Dictionary<string, string> typeHints)
    {
        if (recreate || !await TableExistsAsync(tableName))
        {
            if (await TableExistsAsync(tableName))
            {
                _logger.LogStatus($"Dropping existing table {tableName}", 1);
                await ExecuteNonQueryAsync($"DROP TABLE [{tableName}]");
            }

            _logger.LogStatus($"Creating ingestion table {tableName}", 1);
            var createSql = GenerateCreateTableSql(data, tableName, typeHints);
            await ExecuteNonQueryAsync(createSql);
        }
    }

    public async Task<DataTable> GetTableStructureAsync(string tableName)
    {
        _logger.LogStatus($"Retrieving schema for {tableName}", 1);
        var schema = await GetTableSchemaAsync(tableName);
        var table = new DataTable(tableName);

        foreach (var column in schema)
        {
            var type = MapSqlTypeToType(column.DataType);
            table.Columns.Add(column.ColumnName, type);
        }

        return table;
    }

    public async Task<bool> DoesTableExistAsync(string tableName)
    {
        return await TableExistsAsync(tableName);
    }

    public async Task TruncateTableAsync(string tableName)
    {
        _logger.LogStatus($"Truncating {tableName}", 1);
        await ExecuteNonQueryAsync($"TRUNCATE TABLE [{tableName}]");
    }

    public async Task<List<TruncationWarning>> BulkInsertAsync(
        DataTable data,
        string tableName,
        bool truncateFirst,
        string dataSource = "Ingestion")
    {
        _logger.LogStatus($"Preparing bulk insert to {tableName}", 1);

        if (truncateFirst)
        {
            _logger.LogStatus($"Truncating {tableName}", 1);
            await ExecuteNonQueryAsync($"TRUNCATE TABLE [{tableName}]");
        }

        var tableSchema = await GetTableSchemaAsync(tableName);
        var truncations = DetectTruncations(data, tableSchema, tableName, dataSource);

        if (truncations.Any())
        {
            _logger.LogStatus($"Truncating {truncations.Count} column(s) to fit schema", 3);
            TruncateData(data, tableSchema);
        }

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        using var bulkCopy = new SqlBulkCopy(connection);
        bulkCopy.DestinationTableName = $"[{tableName}]";
        bulkCopy.BatchSize = 10000;
        bulkCopy.BulkCopyTimeout = 0;

        foreach (DataColumn column in data.Columns)
        {
            var targetColumn = tableSchema.FirstOrDefault(c =>
                string.Equals(c.ColumnName, column.ColumnName, StringComparison.OrdinalIgnoreCase));

            if (targetColumn != null)
            {
                bulkCopy.ColumnMappings.Add(column.ColumnName, targetColumn.ColumnName);
            }
        }

        _logger.LogStatus($"Inserting {data.Rows.Count:N0} rows into {tableName}", 1);
        await bulkCopy.WriteToServerAsync(data);
        _logger.LogStatus("Bulk insert complete", 1);

        return truncations;
    }

    public async Task<List<TruncationWarning>> CopyToStagingAsync(
        string sourceTable,
        string targetTable,
        IReadOnlyList<StagingProjectionConfig> projections,
        bool truncateTarget,
        string dataSource)
    {
        _logger.LogStatus($"Copying from {sourceTable} to {targetTable}", 1);

        if (projections.Count == 0)
        {
            throw new InvalidOperationException("Staging projections cannot be empty.");
        }

        var sourceSchema = await GetTableSchemaAsync(sourceTable);
        var targetSchema = await GetTableSchemaAsync(targetTable);

        var applicableProjections = FilterApplicableProjections(sourceTable, projections, sourceSchema);

        if (applicableProjections.Count == 0)
        {
            throw new InvalidOperationException(
                $"No staging projections from '{sourceTable}' can be applied to '{targetTable}' because all require missing ingestion columns.");
        }

        var truncations = await DetectMappedColumnTruncationsAsync(
            sourceTable,
            targetTable,
            applicableProjections,
            targetSchema,
            dataSource);

        if (truncations.Any())
        {
            _logger.LogStatus(
                $"{targetTable}: {truncations.Count} projected column(s) require truncation during staging copy",
                3);
        }

        var selectExpressions = new List<string>();

        foreach (var mapping in applicableProjections)
        {
            var targetSchemaColumn = targetSchema.FirstOrDefault(c =>
                string.Equals(c.ColumnName, mapping.StagingColumn, StringComparison.OrdinalIgnoreCase));

            if (targetSchemaColumn?.MaxLength is > 0 && IsStringLikeType(targetSchemaColumn.DataType))
            {
                selectExpressions.Add(
                    $"LEFT(CONVERT(NVARCHAR(MAX), {mapping.SqlExpression}), {targetSchemaColumn.MaxLength.Value}) AS [{mapping.StagingColumn}]");
            }
            else
            {
                selectExpressions.Add(
                    $"{mapping.SqlExpression} AS [{mapping.StagingColumn}]");
            }
        }

        var targetColumns = string.Join(", ", applicableProjections.Select(p => $"[{p.StagingColumn}]"));
        var sourceSelect = string.Join(", ", selectExpressions);

        var sb = new StringBuilder();

        if (truncateTarget)
        {
            sb.Append("TRUNCATE TABLE ");
            sb.Append("[");
            sb.Append(targetTable);
            sb.Append("]");
            sb.AppendLine(";");
        }

        sb.Append("INSERT INTO ");
        sb.Append("[");
        sb.Append(targetTable);
        sb.Append("]");
        sb.Append(" (");
        sb.Append(targetColumns);
        sb.AppendLine(")");
        sb.Append("SELECT ");
        sb.AppendLine(sourceSelect);
        sb.Append("FROM ");
        sb.Append("[");
        sb.Append(sourceTable);
        sb.Append("]");
        sb.Append(";");

        await ExecuteNonQueryAsync(sb.ToString());

        var count = await GetRecordCountAsync(targetTable);
        _logger.LogStatus($"Copied {count:N0} records to {targetTable}", 1);

        return truncations;
    }

    public async Task<int> ExecuteMergeAsync(string storedProcedure, string finalTable)
    {
        _logger.LogStatus($"Executing merge: {storedProcedure}", 1);

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        var commandText = $"EXEC [dbo].[{storedProcedure}]";
        await using var command = new SqlCommand(commandText, connection);
        command.CommandTimeout = 600;

        var affectedRows = await command.ExecuteNonQueryAsync();

        var count = await GetRecordCountAsync(finalTable);
        _logger.LogStatus($"Merge complete: {count:N0} records in {finalTable}", 1);

        return affectedRows;
    }

    public async Task<int> ExecuteProcedureAsync(
        string schemaName,
        string procedureName,
        int commandTimeoutSeconds = 600,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(schemaName))
            throw new InvalidOperationException("Schema name is required.");

        if (string.IsNullOrWhiteSpace(procedureName))
            throw new InvalidOperationException("Procedure name is required.");

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var commandText = $"EXEC [{schemaName}].[{procedureName}]";
        await using var command = new SqlCommand(commandText, connection);
        command.CommandTimeout = commandTimeoutSeconds;

        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<T>> QueryProcedureAsync<T>(
        string schemaName,
        string procedureName,
        Func<IDataRecord, T> map,
        int commandTimeoutSeconds = 600,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(schemaName))
            throw new InvalidOperationException("Schema name is required.");

        if (string.IsNullOrWhiteSpace(procedureName))
            throw new InvalidOperationException("Procedure name is required.");

        ArgumentNullException.ThrowIfNull(map);

        var results = new List<T>();

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var commandText = $"EXEC [{schemaName}].[{procedureName}]";
        await using var command = new SqlCommand(commandText, connection);
        command.CommandTimeout = commandTimeoutSeconds;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(map(reader));
        }

        return results;
    }
    public async Task<int> UpdateRowsAsync(
        string targetTable,
        DataTable data,
        IReadOnlyList<string> matchColumns,
        IReadOnlyList<string> updateColumns,
        int commandTimeoutSeconds = 600,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(targetTable))
            throw new InvalidOperationException("Target table is required.");

        if (data.Rows.Count == 0)
            return 0;

        if (matchColumns.Count == 0)
            throw new InvalidOperationException("At least one match column is required.");

        if (updateColumns.Count == 0)
            throw new InvalidOperationException("At least one update column is required.");

        var tempTableName = $"#upd_{Guid.NewGuid():N}";
        var schema = await GetTableSchemaAsync(targetTable);
        var schemaByName = schema.ToDictionary(s => s.ColumnName, StringComparer.OrdinalIgnoreCase);

        foreach (var columnName in matchColumns.Concat(updateColumns).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!data.Columns.Contains(columnName))
                throw new InvalidOperationException($"Update data is missing required column '{columnName}'.");

            if (!schemaByName.ContainsKey(columnName))
                throw new InvalidOperationException($"Target table '{targetTable}' does not contain column '{columnName}'.");
        }

        var createTempSql = BuildCreateTempTableSql(tempTableName, data, schemaByName, matchColumns, updateColumns);
        var joinPredicate = string.Join(
            " AND ",
            matchColumns.Select(column =>
                $"((target.[{column}] = src.[{column}]) OR (target.[{column}] IS NULL AND src.[{column}] IS NULL))"));

        var setClause = string.Join(
            ", ",
            updateColumns.Select(column => $"target.[{column}] = src.[{column}]"));

        var updateSql = $"""
            UPDATE target
            SET {setClause}
            FROM [{targetTable}] target
            INNER JOIN [{tempTableName}] src
                ON {joinPredicate};
            SELECT @@ROWCOUNT;
            """;

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using (var createCommand = new SqlCommand(createTempSql, connection))
        {
            createCommand.CommandTimeout = commandTimeoutSeconds;
            await createCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        using (var bulkCopy = new SqlBulkCopy(connection))
        {
            bulkCopy.DestinationTableName = tempTableName;
            bulkCopy.BatchSize = 10000;
            bulkCopy.BulkCopyTimeout = commandTimeoutSeconds;

            foreach (DataColumn column in data.Columns)
            {
                if (matchColumns.Contains(column.ColumnName, StringComparer.OrdinalIgnoreCase) ||
                    updateColumns.Contains(column.ColumnName, StringComparer.OrdinalIgnoreCase))
                {
                    bulkCopy.ColumnMappings.Add(column.ColumnName, column.ColumnName);
                }
            }

            await bulkCopy.WriteToServerAsync(data, cancellationToken);
        }

        await using var updateCommand = new SqlCommand(updateSql, connection);
        updateCommand.CommandTimeout = commandTimeoutSeconds;

        var result = await updateCommand.ExecuteScalarAsync(cancellationToken);
        return result is null or DBNull ? 0 : Convert.ToInt32(result);
    }

    private string BuildCreateTempTableSql(
        string tempTableName,
        DataTable data,
        IReadOnlyDictionary<string, ColumnSchema> schemaByName,
        IReadOnlyList<string> matchColumns,
        IReadOnlyList<string> updateColumns)
    {
        var allColumns = matchColumns
            .Concat(updateColumns)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var columnDefinitions = new List<string>();

        foreach (var columnName in allColumns)
        {
            var schemaColumn = schemaByName[columnName];
            var sqlType = ToSqlColumnDefinition(schemaColumn);
            columnDefinitions.Add($"[{columnName}] {sqlType} NULL");
        }

        return $"""
            CREATE TABLE [{tempTableName}]
            (
                {string.Join(",\n    ", columnDefinitions)}
            );
            """;
    }

    private static string ToSqlColumnDefinition(ColumnSchema column)
    {
        return column.DataType.ToUpperInvariant() switch
        {
            "varchar" => column.MaxLength is null or >= int.MaxValue ? "VARCHAR(MAX)" : $"VARCHAR({column.MaxLength.Value})",
            "nvarchar" => column.MaxLength is null or >= int.MaxValue ? "NVARCHAR(MAX)" : $"NVARCHAR({column.MaxLength.Value})",
            "char" => column.MaxLength is null ? "CHAR(1)" : $"CHAR({column.MaxLength.Value})",
            "nchar" => column.MaxLength is null ? "NCHAR(1)" : $"NCHAR({column.MaxLength.Value})",
            "int" => "INT",
            "bigint" => "BIGINT",
            "bit" => "BIT",
            "uniqueidentifier" => "UNIQUEIDENTIFIER",
            "datetime" => "DATETIME",
            "datetime2" => "DATETIME2",
            "date" => "DATE",
            "time" => "TIME",
            "float" => "FLOAT",
            "real" => "REAL",
            "decimal" => "DECIMAL(38, 10)",
            "numeric" => "NUMERIC(38, 10)",
            "money" => "MONEY",
            "smallmoney" => "SMALLMONEY",
            _ => "NVARCHAR(MAX)"
        };
    }

    private string GenerateCreateTableSql(DataTable data, string tableName, Dictionary<string, string> typeHints)
    {
        var columns = new List<string>();
        foreach (DataColumn column in data.Columns)
        {
            var sqlType = InferSqlType(column, data, typeHints);
            columns.Add($"    [{column.ColumnName}] {sqlType} NULL");
        }

        var columnsText = string.Join(",\n", columns);
        var textImage = columns.Any(c => c.Contains("varchar(max)", StringComparison.InvariantCultureIgnoreCase))
            ? " TEXTIMAGE_ON [PRIMARY]"
            : string.Empty;

        return $"""
                CREATE TABLE [dbo].[{tableName}] 
                (
                    {columnsText}
                ) ON [PRIMARY] {textImage}
                """;
    }

    private string InferSqlType(DataColumn column, DataTable data, Dictionary<string, string> typeHints)
    {
        if (typeHints.TryGetValue(column.ColumnName, out var hint))
        {
            return hint;
        }

        var dataType = column.DataType;

        if (dataType == typeof(int) || dataType == typeof(short) || dataType == typeof(byte))
            return "INT";

        if (dataType == typeof(long))
            return "BIGINT";

        if (dataType == typeof(decimal) || dataType == typeof(double) || dataType == typeof(float))
            return "DECIMAL(18,2)";

        if (dataType == typeof(bool))
            return "BIT";

        if (dataType == typeof(DateTime))
            return "DATETIME2";

        if (dataType == typeof(Guid))
            return "UNIQUEIDENTIFIER";

        if (dataType == typeof(string))
        {
            var detectedMaxLength = 0;
            var sampleSize = Math.Min(1000, data.Rows.Count);

            for (int i = 0; i < sampleSize; i++)
            {
                if (data.Rows[i][column] is string value)
                {
                    detectedMaxLength = Math.Max(detectedMaxLength, value.Length);
                }
            }

            if (detectedMaxLength == 0)
                return "VARCHAR(255)";

            var percentageBuffer = (int)Math.Ceiling(detectedMaxLength * 0.20);
            var appliedBuffer = Math.Max(percentageBuffer, 15);
            var bufferedLength = detectedMaxLength + appliedBuffer;

            _logger.LogStatus(
                $"Sizing ingestion column {column.ColumnName}",
                1,
                $"detected={detectedMaxLength}, buffer={appliedBuffer}, final={bufferedLength}");

            return bufferedLength switch
            {
                <= 50 => "VARCHAR(100)",
                <= 255 => "VARCHAR(500)",
                <= 1000 => "VARCHAR(2000)",
                <= 4000 => "VARCHAR(4000)",
                _ => "VARCHAR(MAX)"
            };
        }

        return "VARCHAR(MAX)";
    }

    private Type MapSqlTypeToType(string sqlType)
    {
        return sqlType.ToUpperInvariant() switch
        {
            "INT" => typeof(int),
            "BIGINT" => typeof(long),
            "BIT" => typeof(bool),
            "DECIMAL" or "NUMERIC" or "MONEY" or "SMALLMONEY" => typeof(decimal),
            "FLOAT" or "REAL" => typeof(double),
            "DATETIME" or "DATETIME2" or "DATE" or "TIME" or "SMALLDATETIME" or "DATETIMEOFFSET" => typeof(DateTime),
            "UNIQUEIDENTIFIER" => typeof(Guid),
            _ => typeof(string)
        };
    }

    private async Task<List<ColumnSchema>> GetTableSchemaAsync(string tableName)
    {
        var query = """
                    SELECT COLUMN_NAME, DATA_TYPE, CHARACTER_MAXIMUM_LENGTH
                    FROM INFORMATION_SCHEMA.COLUMNS
                    WHERE TABLE_NAME = @TableName
                    ORDER BY ORDINAL_POSITION
                    """;

        var schema = new List<ColumnSchema>();

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(query, connection);
        command.Parameters.AddWithValue("@TableName", tableName);

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            schema.Add(new ColumnSchema
            {
                ColumnName = reader.GetString(0),
                DataType = reader.GetString(1),
                MaxLength = reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2)
            });
        }

        schema.ForEach(s => s.MaxLength = s.MaxLength == -1 ? int.MaxValue : s.MaxLength);

        return schema;
    }

    private List<TruncationWarning> DetectTruncations(
        DataTable data,
        List<ColumnSchema> schema,
        string targetTable,
        string source)
    {
        var warnings = new Dictionary<string, TruncationWarning>();

        foreach (DataRow row in data.Rows)
        {
            foreach (DataColumn column in data.Columns)
            {
                var schemaColumn = schema.FirstOrDefault(s =>
                    string.Equals(s.ColumnName, column.ColumnName, StringComparison.OrdinalIgnoreCase));

                if (schemaColumn?.MaxLength != null && row[column] is string value &&
                    value.Length > schemaColumn.MaxLength.Value)
                {
                    if (!warnings.TryGetValue(column.ColumnName, out _))
                    {
                        warnings[column.ColumnName] = new TruncationWarning
                        {
                            ColumnName = column.ColumnName,
                            TargetTable = targetTable,
                            DataSource = source,
                            MaxLength = schemaColumn.MaxLength.Value,
                            ActualLength = value.Length,
                            SampleValue = value[..Math.Min(100, value.Length)],
                            LongestValue = value
                        };
                    }

                    warnings[column.ColumnName].OccurrenceCount++;
                    warnings[column.ColumnName].ActualLength = Math.Max(
                        warnings[column.ColumnName].ActualLength, value.Length);

                    if ((warnings[column.ColumnName].LongestValue?.Length ?? 0) < value.Length)
                    {
                        warnings[column.ColumnName].LongestValue = value;
                    }
                }
            }
        }

        return warnings.Values.ToList();
    }

    private void TruncateData(DataTable data, List<ColumnSchema> schema)
    {
        foreach (DataRow row in data.Rows)
        {
            foreach (DataColumn column in data.Columns)
            {
                var schemaColumn = schema.FirstOrDefault(s =>
                    string.Equals(s.ColumnName, column.ColumnName, StringComparison.OrdinalIgnoreCase));

                if (schemaColumn?.MaxLength != null && row[column] is string value &&
                    value.Length > schemaColumn.MaxLength.Value)
                {
                    row[column] = value[..schemaColumn.MaxLength.Value];
                }
            }
        }
    }

    private async Task<List<TruncationWarning>> DetectMappedColumnTruncationsAsync(
        string sourceTable,
        string targetTable,
        IReadOnlyList<StagingProjectionConfig> projections,
        List<ColumnSchema> targetSchema,
        string dataSource)
    {
        var applicableMappings = projections
            .Select(projection => new
            {
                projection.StagingColumn,
                projection.SqlExpression,
                TargetSchema = targetSchema.FirstOrDefault(c =>
                    string.Equals(c.ColumnName, projection.StagingColumn, StringComparison.OrdinalIgnoreCase))
            })
            .Where(x => !string.IsNullOrWhiteSpace(x.StagingColumn))
            .Where(x => !string.IsNullOrWhiteSpace(x.SqlExpression))
            .Where(x => x.TargetSchema?.MaxLength is > 0 && IsStringLikeType(x.TargetSchema.DataType))
            .ToList();

        if (applicableMappings.Count == 0)
        {
            return [];
        }

        var sqlParts = new List<string>();

        foreach (var mapping in applicableMappings)
        {
            var maxLength = mapping.TargetSchema!.MaxLength!.Value;

            sqlParts.Add($"""
                          SELECT
                              '{mapping.StagingColumn}' AS ColumnName,
                              {maxLength} AS MaxLength,
                              COUNT(*) AS OccurrenceCount,
                              MAX(LEN(CONVERT(NVARCHAR(MAX), {mapping.SqlExpression}))) AS ActualLength,
                              (
                                  SELECT TOP (1) CONVERT(NVARCHAR(MAX), {mapping.SqlExpression})
                                  FROM [{sourceTable}] src2
                                  WHERE LEN(CONVERT(NVARCHAR(MAX), {mapping.SqlExpression})) > {maxLength}
                                  ORDER BY LEN(CONVERT(NVARCHAR(MAX), {mapping.SqlExpression})) DESC,
                                           CONVERT(NVARCHAR(MAX), {mapping.SqlExpression}) DESC
                              ) AS LongestValue
                          FROM [{sourceTable}] src
                          WHERE LEN(CONVERT(NVARCHAR(MAX), {mapping.SqlExpression})) > {maxLength}
                          """);
        }

        var sql = string.Join("\nUNION ALL\n", sqlParts);

        var warnings = new List<TruncationWarning>();

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(sql, connection);
        command.CommandTimeout = 600;

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var occurrenceCount = reader.IsDBNull(2) ? 0 : Convert.ToInt32(reader.GetValue(2));
            if (occurrenceCount <= 0)
            {
                continue;
            }

            var longestValue = reader.IsDBNull(4) ? null : reader.GetString(4);

            warnings.Add(new TruncationWarning
            {
                ColumnName = reader.GetString(0),
                TargetTable = targetTable,
                DataSource = dataSource,
                MaxLength = reader.GetInt32(1),
                OccurrenceCount = occurrenceCount,
                ActualLength = reader.IsDBNull(3) ? 0 : Convert.ToInt32(reader.GetValue(3)),
                LongestValue = longestValue,
                SampleValue = longestValue?[..Math.Min(100, longestValue.Length)]
            });
        }

        return warnings;
    }

    private List<StagingProjectionConfig> FilterApplicableProjections(
        string sourceTable,
        IReadOnlyList<StagingProjectionConfig> projections,
        IReadOnlyCollection<ColumnSchema> sourceSchema)
    {
        var availableColumns = sourceSchema
            .Select(column => column.ColumnName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var applicable = new List<StagingProjectionConfig>();

        foreach (var projection in projections)
        {
            if (string.IsNullOrWhiteSpace(projection.StagingColumn) ||
                string.IsNullOrWhiteSpace(projection.SqlExpression))
            {
                continue;
            }

            var referencedColumns = GetReferencedColumns(projection.SqlExpression);
            var missingColumns = referencedColumns
                .Where(column => !availableColumns.Contains(column))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (missingColumns.Length > 0)
            {
                _logger.LogStatus(
                    $"Skipping staging projection for [{projection.StagingColumn}] from {sourceTable}",
                    2,
                    $"Missing ingestion column(s): {string.Join(", ", missingColumns)}; expression: {projection.SqlExpression}");
                continue;
            }

            applicable.Add(projection);
        }

        return applicable;
    }

    private static IReadOnlyList<string> GetReferencedColumns(string sqlExpression)
    {
        if (string.IsNullOrWhiteSpace(sqlExpression))
        {
            return [];
        }

        var matches = Regex.Matches(sqlExpression, @"(?<!\.)\[(?<name>[^\]]+)\]");
        var columns = new List<string>();

        foreach (Match match in matches)
        {
            var columnName = match.Groups["name"].Value.Trim();

            if (!string.IsNullOrWhiteSpace(columnName))
            {
                columns.Add(columnName);
            }
        }

        return columns;
    }

    private static bool IsStringLikeType(string sqlType)
    {
        return sqlType.Equals("varchar", StringComparison.OrdinalIgnoreCase)
               || sqlType.Equals("nvarchar", StringComparison.OrdinalIgnoreCase)
               || sqlType.Equals("char", StringComparison.OrdinalIgnoreCase)
               || sqlType.Equals("nchar", StringComparison.OrdinalIgnoreCase)
               || sqlType.Equals("text", StringComparison.OrdinalIgnoreCase)
               || sqlType.Equals("ntext", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<bool> TableExistsAsync(string tableName)
    {
        var query = """
                    SELECT COUNT(*)
                    FROM INFORMATION_SCHEMA.TABLES
                    WHERE TABLE_NAME = @TableName
                    """;

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(query, connection);
        command.Parameters.AddWithValue("@TableName", tableName);

        var count = (int)(await command.ExecuteScalarAsync() ?? 0);
        return count > 0;
    }

    private async Task ExecuteNonQueryAsync(string sql)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(sql, connection);
        command.CommandTimeout = 600;
        await command.ExecuteNonQueryAsync();
    }

    private async Task<int> GetRecordCountAsync(string tableName)
    {
        var query = $"SELECT COUNT(*) FROM [{tableName}]";

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(query, connection);
        return (int)(await command.ExecuteScalarAsync() ?? 0);
    }

    private sealed class ColumnSchema
    {
        public string ColumnName { get; set; } = string.Empty;
        public string DataType { get; set; } = string.Empty;
        public int? MaxLength { get; set; }
    }
}