using System.DirectoryServices.Protocols;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Plugin.AdData.Models;

namespace Ingestor.Plugin.AdData;

internal sealed class AdUserDomainCollector : AdDomainCollectorBase
{
    public AdUserDomainCollector(AdDataPlugin plugin, IIngestionLogger logger)
        : base(plugin, logger)
    {
    }

    protected override string CollectorName => "AdUser";
    protected override string DatasetName => "Users";
    protected override string TableName => "AdUser";

    protected override AdCollectorConfig? GetCollectorConfig(AdPluginOptions options) => options.AdUser;

}