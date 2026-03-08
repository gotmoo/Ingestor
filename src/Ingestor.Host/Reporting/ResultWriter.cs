using Ingestor.Abstractions.Models;

namespace Ingestor.Host.Reporting;

public static class ResultWriter
{
    public static void PrintResult(IngestionResult result)
    {
        var report = ResultReportFormatter.FormatConsole(result);

        if (!string.IsNullOrWhiteSpace(report))
        {
            Console.WriteLine(report);
        }
    }

    public static void PrintSummary(List<IngestionResult> results)
    {
        var summary = SummaryReportFormatter.FormatConsole(results);

        if (!string.IsNullOrWhiteSpace(summary))
        {
            Console.WriteLine(summary);
        }
    }
}