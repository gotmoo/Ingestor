namespace Ingestor.Core.Secrets;

public class CyberArkOptions
{
    public string BaseUrl { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public string AccountsEndpointPath { get; set; } = "/AIMWebService/api/Accounts";
    public bool UseDefaultCredentials { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 30;
}