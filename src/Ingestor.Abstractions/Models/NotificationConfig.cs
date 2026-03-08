namespace Ingestor.Abstractions.Models;
public class NotificationConfig
{
    public bool EmailOnTruncation { get; set; } = true;
    public bool EmailOnError { get; set; } = true;
    public List<string> Recipients { get; set; } = new();
}
