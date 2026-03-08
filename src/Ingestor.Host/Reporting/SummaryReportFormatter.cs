using System.Text;
using Ingestor.Abstractions.Models;

namespace Ingestor.Host.Reporting;

public static class SummaryReportFormatter
{
    public static string FormatConsole(IReadOnlyCollection<IngestionResult> results)
    {
        if (!results.Any())
            return string.Empty;

        var sb = new StringBuilder();

        sb.AppendLine();
        sb.AppendLine();
        sb.AppendLine($"{'=',60}");
        sb.AppendLine("SUMMARY");
        sb.AppendLine($"{'=',60}");

        var successCount = results.Count(r => r.Success);
        var failCount = results.Count(r => !r.Success);
        var totalDuration = TimeSpan.FromTicks(results.Sum(r => r.Duration.Ticks));
        var totalRecords = results.Sum(r => r.RecordsFetched);
        var totalInserted = results.Sum(r => r.RecordsInserted);
        var totalTruncationColumns = results.Sum(r => r.Truncations.Count);

        sb.AppendLine($"Total Data Sources: {results.Count}");
        sb.AppendLine($"  Successful: {successCount}");
        sb.AppendLine($"  Failed: {failCount}");
        sb.AppendLine($"Total Duration: {totalDuration.TotalMinutes:F2} minutes");
        sb.AppendLine($"Total Records Fetched: {totalRecords:N0}");
        sb.AppendLine($"Total Records Inserted: {totalInserted:N0}");
        sb.AppendLine($"Total Truncation Columns: {totalTruncationColumns:N0}");

        var topTruncations = results
            .SelectMany(r => r.Truncations.Select(t => new { r.DataSourceName, Warning = t }))
            .OrderBy(x => x.Warning.TargetTable)
            .ThenBy(x => x.Warning.DataSource)
            .ThenByDescending(x => x.Warning.OccurrenceCount)
            .ThenBy(x => x.Warning.ColumnName)
            .Take(10)
            .ToList();

        if (topTruncations.Any())
        {
            sb.AppendLine();
            sb.AppendLine("Top Truncations:");
            foreach (var item in topTruncations)
            {
                sb.AppendLine(
                    $"  - {item.DataSourceName} | table={item.Warning.TargetTable} | source={item.Warning.DataSource} | column={item.Warning.ColumnName} | impacted={item.Warning.OccurrenceCount:N0} | max={item.Warning.MaxLength} | actual={item.Warning.ActualLength}");
            }
        }

        sb.AppendLine();
        sb.AppendLine($"Completed: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

        return sb.ToString().TrimEnd();
    }

    public static string FormatPlainText(IReadOnlyCollection<IngestionResult> results)
    {
        if (!results.Any())
            return "No ingestion results available.";

        var sb = new StringBuilder();

        sb.AppendLine("SUMMARY");
        sb.AppendLine(new string('=', 80));

        var successCount = results.Count(r => r.Success);
        var failCount = results.Count(r => !r.Success);
        var totalDuration = TimeSpan.FromTicks(results.Sum(r => r.Duration.Ticks));
        var totalRecords = results.Sum(r => r.RecordsFetched);
        var totalInserted = results.Sum(r => r.RecordsInserted);
        var totalTruncationColumns = results.Sum(r => r.Truncations.Count);

        sb.AppendLine($"Total Data Sources : {results.Count}");
        sb.AppendLine($"Successful         : {successCount}");
        sb.AppendLine($"Failed             : {failCount}");
        sb.AppendLine($"Total Duration     : {totalDuration.TotalMinutes:F2} minutes");
        sb.AppendLine($"Records Fetched    : {totalRecords:N0}");
        sb.AppendLine($"Records Inserted   : {totalInserted:N0}");
        sb.AppendLine($"Truncation Columns : {totalTruncationColumns:N0}");
        sb.AppendLine();

        foreach (var result in results.OrderBy(r => r.DataSourceName))
        {
            sb.AppendLine($"{(result.Success ? "[SUCCESS]" : "[FAILED]")} {result.DataSourceName}");
            sb.AppendLine($"  Duration         : {result.Duration.TotalMinutes:F2} minutes");
            sb.AppendLine($"  Records Fetched  : {result.RecordsFetched:N0}");
            sb.AppendLine($"  Records Inserted : {result.RecordsInserted:N0}");
            sb.AppendLine($"  Final Table Count: {result.RecordsInFinalTable:N0}");
            sb.AppendLine($"  Warnings         : {result.Warnings.Count}");
            sb.AppendLine($"  Errors           : {result.Errors.Count}");
            sb.AppendLine($"  Truncations      : {result.Truncations.Count}");
            sb.AppendLine();
        }

        var topTruncations = results
            .SelectMany(r => r.Truncations.Select(t => new { r.DataSourceName, Warning = t }))
            .OrderBy(x => x.Warning.TargetTable)
            .ThenBy(x => x.Warning.DataSource)
            .ThenByDescending(x => x.Warning.OccurrenceCount)
            .ThenBy(x => x.Warning.ColumnName)
            .Take(10)
            .ToList();

        if (topTruncations.Any())
        {
            sb.AppendLine("Top Truncations");
            sb.AppendLine(new string('-', 80));

            foreach (var item in topTruncations)
            {
                sb.AppendLine($"Data Source : {item.DataSourceName}");
                sb.AppendLine($"Table       : {item.Warning.TargetTable}");
                sb.AppendLine($"Origin      : {item.Warning.DataSource}");
                sb.AppendLine($"Column      : {item.Warning.ColumnName}");
                sb.AppendLine($"Impacted    : {item.Warning.OccurrenceCount:N0}");
                sb.AppendLine($"Max Length  : {item.Warning.MaxLength}");
                sb.AppendLine($"Actual      : {item.Warning.ActualLength}");
                sb.AppendLine(new string('-', 80));
            }
        }

        return sb.ToString().TrimEnd();
    }
}