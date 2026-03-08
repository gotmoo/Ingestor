using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;
using Microsoft.Data.SqlClient;

namespace Ingestor.Host.Services;

public class IngestionLoggerService : IIngestionLogger
{
    private readonly string _connectionString;
    public Guid RequestId { get; }

    public IngestionLoggerService(string sqlInstance, string database, Guid? requestId = null)
    {
        _connectionString =
            $"Data Source={sqlInstance};Database={database};Integrated Security=True;TrustServerCertificate=True;";
        RequestId = requestId ?? Guid.NewGuid();
    }

    public void LogStatus(string status, int logLevel = 2, string detail = "")
    {
        try
        {
            var originalStatus = status;
            var originalDetail = detail;

            status = status.Replace("'", "''");
            detail = detail.Replace("'", "''");

            if (status.Length > 80)
                status = status.Substring(0, 80);

            if (detail.Length > 1500)
                detail = detail.Substring(0, 1500);

            var updateStatus = $@"
                UPDATE ApiRequests
                SET [Status] = '{status}', [StatusTime] = GETUTCDATE()
                WHERE Id = '{RequestId}'";

            var addLog = $@"
                INSERT INTO [dbo].[ApiRequestLogs]
                ([RequestId], [TimeStamp], [Status], [LogLevel], [Detail])
                VALUES
                ('{RequestId}', GETUTCDATE(), '{status}', {logLevel}, '{detail}')";

            ExecuteNonQuery(updateStatus);
            ExecuteNonQuery(addLog);

            var levelStr = logLevel switch
            {
                1 => "[DEBUG]",
                2 => "[INFO]",
                3 => "[WARN]",
                4 => "[ERROR]",
                _ => "[INFO]"
            };

            Console.WriteLine($"{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} {levelStr} {originalStatus}");
            if (!string.IsNullOrWhiteSpace(originalDetail))
            {
                Console.WriteLine($"  {originalDetail}");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to log status: {ex.Message}");
        }
    }

    public void LogError(string status, Exception ex)
    {
        var detail = $"{ex.GetType().Name}: {ex.Message}";
        LogStatus(status, 4, detail);
    }

    public async Task<int> GetFinalRecordCountAsync(string tableName)
    {
        var query = $"SELECT COUNT(*) FROM [{tableName}]";

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(query, connection);
        return (int)(await command.ExecuteScalarAsync() ?? 0);
    }

    private void ExecuteNonQuery(string sql)
    {
        try
        {
            using var connection = new SqlConnection(_connectionString);
            connection.Open();

            using var command = new SqlCommand(sql, connection);
            command.CommandTimeout = 30;
            command.ExecuteNonQuery();
        }
        catch
        {
            // Ignore logging failures
        }
    }
}