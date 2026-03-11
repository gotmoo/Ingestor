using System.Text.RegularExpressions;
using Ingestor.Plugin.AdData.Models;

namespace Ingestor.Plugin.AdData;

internal static class ConfigValidation
{
    private static readonly HashSet<string> SupportedAuthenticationModes =
    [
        "DefaultCredentials",
        "ExplicitUser",
        "Anonymous"
    ];

    private static readonly HashSet<string> SupportedLdapProtocols =
    [
        "LDAP",
        "LDAPS"
    ];

    private static readonly HashSet<string> SupportedPropertyTypes =
    [
        "string",
        "datetime",
        "datetimeoffset",
        "bool",
        "boolean",
        "int16",
        "short",
        "int32",
        "int",
        "int64",
        "long",
        "guid",
        "double",
        "decimal"
    ];

    private static readonly HashSet<string> SupportedAdUserCalculatedFunctions =
    [
        "GetDomain",
        "IsEnabled",
        "GetHomedriveServer",
        "GetCollectionTime"
    ];

    private static readonly HashSet<string> SupportedAdComputerCalculatedFunctions =
    [
        "GetDomain",
        "IsEnabled",
        "GetCollectionTime"
    ];

    private static readonly Regex ProjectionColumnRegex =
        new(@"\[(?<column>[^\]]+)\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static void ValidateConfiguration(string pluginName, AdPluginOptions options)
    {
        var errors = new List<string>();

        ValidateDomains(options, errors);
        ValidateCollector("AdUser", options.AdUser, options.Domains, SupportedAdUserCalculatedFunctions, errors);
        ValidateCollector("AdComputer", options.AdComputer, options.Domains, SupportedAdComputerCalculatedFunctions,
            errors);

        if (errors.Count == 0)
            return;

        var message = $"{pluginName}: Configuration validation failed:{Environment.NewLine} - " +
                      string.Join($"{Environment.NewLine} - ", errors);

        throw new InvalidOperationException(message);
    }

    private static void ValidateDomains(AdPluginOptions options, ICollection<string> errors)
    {
        var seenDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var domain in options.Domains)
        {
            if (string.IsNullOrWhiteSpace(domain.Domain))
            {
                errors.Add("A domain entry is missing 'Domain'.");
                continue;
            }

            if (!seenDomains.Add(domain.Domain))
            {
                errors.Add($"Domain '{domain.Domain}' is defined more than once.");
            }

            if (string.IsNullOrWhiteSpace(domain.DnsName))
            {
                errors.Add($"Domain '{domain.Domain}' is missing 'DnsName'.");
            }

            if (domain.LdapPort <= 0)
            {
                errors.Add($"Domain '{domain.Domain}' has invalid 'LdapPort' value '{domain.LdapPort}'.");
            }

            if (string.IsNullOrWhiteSpace(domain.LdapProtocol) ||
                !SupportedLdapProtocols.Contains(domain.LdapProtocol))
            {
                errors.Add(
                    $"Domain '{domain.Domain}' has unsupported 'LdapProtocol' value '{domain.LdapProtocol}'. " +
                    $"Supported values: {string.Join(", ", SupportedLdapProtocols)}.");
            }

            if (string.IsNullOrWhiteSpace(domain.Authentication) ||
                !SupportedAuthenticationModes.Contains(domain.Authentication))
            {
                errors.Add(
                    $"Domain '{domain.Domain}' has unsupported 'Authentication' value '{domain.Authentication}'. " +
                    $"Supported values: {string.Join(", ", SupportedAuthenticationModes)}.");
            }

            if (string.Equals(domain.Authentication, "ExplicitUser", StringComparison.OrdinalIgnoreCase))
            {
                if (!domain.SecretReferences.ContainsKey("UserName"))
                {
                    errors.Add(
                        $"Domain '{domain.Domain}' uses 'ExplicitUser' authentication but is missing 'SecretReferences.UserName'.");
                }

                if (!domain.SecretReferences.ContainsKey("UserPassword"))
                {
                    errors.Add(
                        $"Domain '{domain.Domain}' uses 'ExplicitUser' authentication but is missing 'SecretReferences.UserPassword'.");
                }
            }
        }
    }

    private static void ValidateCollector(
        string collectorName,
        AdCollectorConfig? collector,
        IReadOnlyCollection<AdDomainConfig> domains,
        IReadOnlySet<string> supportedFunctions,
        ICollection<string> errors)
    {
        if (collector is null)
            return;

        if (collector.DomainIngestionTable.Count == 0)
        {
            errors.Add($"Collector '{collectorName}' must define at least one 'DomainIngestionTable' entry.");
        }

        if (string.IsNullOrWhiteSpace(collector.LdapFilter))
        {
            errors.Add($"Collector '{collectorName}' is missing 'LdapFilter'.");
        }

        if (string.IsNullOrWhiteSpace(collector.StagingTable))
        {
            errors.Add($"Collector '{collectorName}' is missing 'StagingTable'.");
        }

        if (string.IsNullOrWhiteSpace(collector.FinalTable))
        {
            errors.Add($"Collector '{collectorName}' is missing 'FinalTable'.");
        }

        if (string.IsNullOrWhiteSpace(collector.MergeProcedure))
        {
            errors.Add($"Collector '{collectorName}' is missing 'MergeProcedure'.");
        }

        if (collector.DefaultProperties.Count == 0)
        {
            errors.Add($"Collector '{collectorName}' must define at least one 'DefaultProperties' entry.");
        }

        if (collector.StagingProjection.Count == 0)
        {
            errors.Add($"Collector '{collectorName}' must define at least one 'StagingProjection' entry.");
        }

        foreach (var property in collector.DefaultProperties)
        {
            ValidatePropertyDefinition(collectorName, "DefaultProperties", property.Key, property.Value, errors);
        }

        foreach (var overrideEntry in collector.DomainOverrides)
        {
            if (!domains.Any(x => string.Equals(x.Domain, overrideEntry.Key, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add(
                    $"Collector '{collectorName}' has 'DomainOverrides' entry for unknown domain '{overrideEntry.Key}'.");
            }

            if (overrideEntry.Value.DomainProperties.Count == 0)
            {
                errors.Add(
                    $"Collector '{collectorName}' domain override '{overrideEntry.Key}' must define at least one 'DomainProperties' entry.");
            }

            foreach (var property in overrideEntry.Value.DomainProperties)
            {
                ValidatePropertyDefinition(
                    collectorName,
                    $"DomainOverrides.{overrideEntry.Key}.DomainProperties",
                    property.Key,
                    property.Value,
                    errors);
            }
        }

        foreach (var domainTable in collector.DomainIngestionTable)
        {
            if (!domains.Any(x => string.Equals(x.Domain, domainTable.Key, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add(
                    $"Collector '{collectorName}' references unknown domain '{domainTable.Key}' in 'DomainIngestionTable'.");
            }

            if (string.IsNullOrWhiteSpace(domainTable.Value))
            {
                errors.Add(
                    $"Collector '{collectorName}' has an empty ingestion table name for domain '{domainTable.Key}'.");
            }
        }

        foreach (var calculatedProperty in collector.CalculatedProperties)
        {
            if (string.IsNullOrWhiteSpace(calculatedProperty.Key))
            {
                errors.Add($"Collector '{collectorName}' contains a calculated property with an empty name.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(calculatedProperty.Value.Function))
            {
                errors.Add(
                    $"Collector '{collectorName}' calculated property '{calculatedProperty.Key}' is missing 'Function'.");
                continue;
            }

            if (!supportedFunctions.Contains(calculatedProperty.Value.Function))
            {
                errors.Add(
                    $"Collector '{collectorName}' calculated property '{calculatedProperty.Key}' uses unsupported function '{calculatedProperty.Value.Function}'. " +
                    $"Supported values: {string.Join(", ", supportedFunctions.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))}.");
            }
        }

        foreach (var projection in collector.StagingProjection)
        {
            if (string.IsNullOrWhiteSpace(projection.Key))
            {
                errors.Add(
                    $"Collector '{collectorName}' contains a staging projection with an empty target column name.");
            }

            if (string.IsNullOrWhiteSpace(projection.Value))
            {
                errors.Add(
                    $"Collector '{collectorName}' staging projection '{projection.Key}' has an empty expression.");
            }
        }

        foreach (var domain in domains.Where(x => collector.IncludesDomain(x.Domain)))
        {
            ValidateCollectorProjectionForDomain(collectorName, collector, domain, errors);
        }
    }

    private static void ValidatePropertyDefinition(
        string collectorName,
        string sectionName,
        string propertyName,
        AdPropertyDefinition property,
        ICollection<string> errors)
    {
        if (string.IsNullOrWhiteSpace(propertyName))
        {
            errors.Add($"Collector '{collectorName}' section '{sectionName}' contains an empty property name.");
            return;
        }

        if (string.IsNullOrWhiteSpace(property.TypeName))
        {
            errors.Add($"Collector '{collectorName}' property '{propertyName}' in '{sectionName}' is missing a type.");
            return;
        }

        if (!SupportedPropertyTypes.Contains(property.TypeName))
        {
            errors.Add(
                $"Collector '{collectorName}' property '{propertyName}' in '{sectionName}' has unsupported type '{property.TypeName}'. " +
                $"Supported values: {string.Join(", ", SupportedPropertyTypes.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))}.");
        }
    }

    private static void ValidateCollectorProjectionForDomain(
        string collectorName,
        AdCollectorConfig collector,
        AdDomainConfig domain,
        ICollection<string> errors)
    {
        var effectivePropertyNames = collector.DomainOverrides.TryGetValue(domain.Domain, out var domainOverride) &&
                                     domainOverride.DomainProperties.Count > 0
            ? domainOverride.DomainProperties.Keys
            : collector.DefaultProperties.Keys;

        var availableColumns = new HashSet<string>(effectivePropertyNames, StringComparer.OrdinalIgnoreCase)
        {
            "Deleted",
            "CollectedAtUtc"
        };

        foreach (var calculatedProperty in collector.CalculatedProperties.Keys)
        {
            availableColumns.Add(calculatedProperty);
        }

        foreach (var projection in collector.StagingProjection)
        {
            foreach (Match match in ProjectionColumnRegex.Matches(projection.Value))
            {
                var referencedColumn = match.Groups["column"].Value;
                if (string.IsNullOrWhiteSpace(referencedColumn))
                    continue;

                if (!availableColumns.Contains(referencedColumn))
                {
                    // errors.Add(
                    //     $"Collector '{collectorName}' staging projection '{projection.Key}' references missing column '{referencedColumn}' for domain '{domain.Domain}'.");
                }
            }
        }
    }
}