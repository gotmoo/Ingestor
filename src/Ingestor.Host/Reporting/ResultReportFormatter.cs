using System.Text;
using Ingestor.Abstractions.Models;

namespace Ingestor.Host.Reporting;

public static class ResultReportFormatter
{
    public static string FormatConsole(IngestionResult result)
    {
        var sb = new StringBuilder();

        sb.AppendLine($"\n{(result.Success ? "[SUCCESS]" : "[FAILED]")} {result.DataSourceName}");
        sb.AppendLine($"  Duration: {result.Duration.TotalMinutes:F2} minutes");
        sb.AppendLine($"  Records Fetched: {result.RecordsFetched:N0}");
        sb.AppendLine($"  Records Inserted: {result.RecordsInserted:N0}");
        sb.AppendLine($"  Final Table Count: {result.RecordsInFinalTable:N0}");

        if (result.Truncations.Any())
        {
            sb.AppendLine($"  Truncations: {result.Truncations.Count} column(s)");
            sb.AppendLine(TruncationReportFormatter.FormatConsole(result.Truncations));
        }

        if (result.Warnings.Any())
        {
            sb.AppendLine($"  Warnings: {result.Warnings.Count}");
            foreach (var warning in result.Warnings.Take(5))
            {
                sb.AppendLine($"    - {warning}");
            }
        }

        if (result.Errors.Any())
        {
            sb.AppendLine($"  Errors: {result.Errors.Count}");
            foreach (var error in result.Errors.Take(5))
            {
                sb.AppendLine($"    - {error}");
            }
        }

        return sb.ToString().TrimEnd();
    }

    public static string FormatPlainText(IngestionResult result)
    {
        var sb = new StringBuilder();

        sb.AppendLine($"{(result.Success ? "[SUCCESS]" : "[FAILED]")} {result.DataSourceName}");
        sb.AppendLine(new string('=', 80));
        sb.AppendLine($"Duration         : {result.Duration.TotalMinutes:F2} minutes");
        sb.AppendLine($"Records Fetched  : {result.RecordsFetched:N0}");
        sb.AppendLine($"Records Inserted : {result.RecordsInserted:N0}");
        sb.AppendLine($"Final Table Count: {result.RecordsInFinalTable:N0}");
        sb.AppendLine($"Warnings         : {result.Warnings.Count}");
        sb.AppendLine($"Errors           : {result.Errors.Count}");
        sb.AppendLine($"Truncations      : {result.Truncations.Count}");

        if (result.Truncations.Any())
        {
            sb.AppendLine();
            sb.AppendLine(TruncationReportFormatter.FormatPlainText(result.Truncations));
        }

        if (result.Warnings.Any())
        {
            sb.AppendLine();
            sb.AppendLine("Warnings");
            sb.AppendLine(new string('-', 80));
            foreach (var warning in result.Warnings)
            {
                sb.AppendLine($"- {warning}");
            }
        }

        if (result.Errors.Any())
        {
            sb.AppendLine();
            sb.AppendLine("Errors");
            sb.AppendLine(new string('-', 80));
            foreach (var error in result.Errors)
            {
                sb.AppendLine($"- {error}");
            }
        }

        return sb.ToString().TrimEnd();
    }
}