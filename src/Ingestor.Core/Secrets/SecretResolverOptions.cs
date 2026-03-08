namespace Ingestor.Core.Secrets;

public class SecretResolverOptions
{
    public string JsonFilePath { get; set; } = "secrets.json";
    public CyberArkOptions CyberArk { get; set; } = new();
}