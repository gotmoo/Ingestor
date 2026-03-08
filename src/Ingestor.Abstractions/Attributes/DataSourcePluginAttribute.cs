namespace Ingestor.Abstractions.Attributes;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class DataSourcePluginAttribute : Attribute
{
    public DataSourcePluginAttribute(string name)
    {
        Name = name;
    }

    public string Name { get; }
}