using System.DirectoryServices.Protocols;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Plugin.AdData.Models;

namespace Ingestor.Plugin.AdData;

internal sealed class AdComputerDomainCollector : AdDomainCollectorBase
{
    public AdComputerDomainCollector(AdDataPlugin plugin, IIngestionLogger logger)
        : base(plugin, logger)
    {
    }

    protected override string CollectorName => "AdComputer";
    protected override string DatasetName => "Computers";
    protected override string TableName => "AdComputer";

    protected override AdCollectorConfig? GetCollectorConfig(AdPluginOptions options) => options.AdComputer;


}