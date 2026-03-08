using System.Text;
using Ingestor.Abstractions.Models;

namespace Ingestor.Host.Reporting;

public static class TruncationReportFormatter
{
    public static string FormatConsole(IEnumerable<TruncationWarning> truncations, int maxItems = 20, int maxValueLength = 140)
    {
        var ordered = OrderTruncations(truncations)
            .Take(maxItems)
            .ToList();

        if (!ordered.Any())
        {
            return "No truncations detected.";
        }

        var sb = new StringBuilder();

        foreach (var truncation in ordered)
        {
            sb.AppendLine(
                $"    - table={truncation.TargetTable}, source={truncation.DataSource}, column={truncation.ColumnName}");
            sb.AppendLine(
                $"      impacted={truncation.OccurrenceCount:N0}, max={truncation.MaxLength}, actual={truncation.ActualLength}");
            sb.AppendLine(
                $"      longest={FormatValue(truncation.LongestValue, maxValueLength)}");
        }

        return sb.ToString().TrimEnd();
    }

    public static string FormatPlainText(IEnumerable<TruncationWarning> truncations, int maxItems = 50, int maxValueLength = 250)
    {
        var ordered = OrderTruncations(truncations)
            .Take(maxItems)
            .ToList();

        if (!ordered.Any())
        {
            return "No truncations detected.";
        }

        var sb = new StringBuilder();

        sb.AppendLine("Truncation Report");
        sb.AppendLine(new string('=', 80));

        foreach (var truncation in ordered)
        {
            sb.AppendLine($"Target Table : {truncation.TargetTable}");
            sb.AppendLine($"Data Source  : {truncation.DataSource}");
            sb.AppendLine($"Column       : {truncation.ColumnName}");
            sb.AppendLine($"Impacted     : {truncation.OccurrenceCount:N0}");
            sb.AppendLine($"Max Length   : {truncation.MaxLength}");
            sb.AppendLine($"Actual Length: {truncation.ActualLength}");
            sb.AppendLine($"Longest Value: {FormatValue(truncation.LongestValue, maxValueLength)}");
            sb.AppendLine(new string('-', 80));
        }

        return sb.ToString().TrimEnd();
    }

    public static string FormatSummary(IEnumerable<TruncationWarning> truncations, int maxItems = 10)
    {
        var ordered = OrderTruncations(truncations)
            .Take(maxItems)
            .ToList();

        if (!ordered.Any())
        {
            return "No truncations detected.";
        }

        var lines = ordered.Select(t =>
            $"{t.TargetTable} | {t.DataSource} | {t.ColumnName} | impacted={t.OccurrenceCount:N0} | max={t.MaxLength} | actual={t.ActualLength}");

        return string.Join(Environment.NewLine, lines);
    }

    private static IEnumerable<TruncationWarning> OrderTruncations(IEnumerable<TruncationWarning> truncations)
    {
        return truncations
            .OrderBy(t => t.TargetTable)
            .ThenBy(t => t.DataSource)
            .ThenByDescending(t => t.OccurrenceCount)
            .ThenBy(t => t.ColumnName);
    }

    private static string FormatValue(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "<null>";

        value = value.Replace(Environment.NewLine, " ")
                     .Replace("\n", " ")
                     .Replace("\r", " ");

        return value.Length <= maxLength
            ? value
            : value[..(maxLength - 3)] + "...";
    }
}