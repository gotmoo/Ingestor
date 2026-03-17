using System.Data;
using System.DirectoryServices.Protocols;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Ingestor.Abstractions.Interfaces;
using Ingestor.Abstractions.Models;
using Ingestor.Plugin.DomainGroupMembers.Models;

namespace Ingestor.Plugin.DomainGroupMembers;

internal sealed class CollectGroupMembers
{
    private static readonly Regex FspSidRegex = new(
        @"CN=(S-\d-\d+(?:-\d+)+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private const int IngestionChunkSize = 10_000;

    private readonly Func<DomainGroupMemberPluginOptions, DomainGroupMemberCollectorConfig?> _collectorSelector;

    public CollectGroupMembers(
        DomainGroupMembersPlugin plugin,
        IIngestionLogger logger,
        AdCollectorDefinition definition)
    {
        Plugin = plugin;
        Logger = logger;
        CollectorName = definition.CollectorName;
        DatasetName = definition.DatasetName;
        TableName = definition.TableName;
        _collectorSelector = definition.Selector;
    }

    private DomainGroupMembersPlugin Plugin { get; }
    private IIngestionLogger Logger { get; }
    private string CollectorName { get; }
    private string DatasetName { get; }
    private string TableName { get; }

    private DomainGroupMemberCollectorConfig? GetCollectorConfig(DomainGroupMemberPluginOptions options) =>
        _collectorSelector(options);

    public async Task<CollectorExecutionResult> CollectAsync(
        DataSourceConfig config,
        DomainGroupMemberPluginOptions options,
        AdDomainConfig domain,
        IDataPipelineSink sink,
        CancellationToken cancellationToken = default)
    {
        var collector = GetCollectorConfig(options);
        if (collector is null)
        {
            Logger.LogStatus(
                $"{Plugin.Name}: {CollectorName} collector is not configured. Skipping domain '{domain.Domain}'.",
                1);
            return CollectorExecutionResult.CreateSkipped(CollectorName);
        }

        try
        {
            var collectedAtUtc = DateTime.UtcNow;

            Logger.LogStatus(
                $"{Plugin.Name}: Collecting {CollectorName} data from domain '{domain.Domain}' via '{domain.DnsName}'.",
                1);

            using var client = Plugin.CreateClient(domain, config);
            var searchBase = string.IsNullOrWhiteSpace(domain.SearchBase)
                ? await client.DiscoverDefaultNamingContextAsync(cancellationToken)
                : domain.SearchBase;

            Logger.LogStatus(
                $"{Plugin.Name}: Using search base '{searchBase}' for {CollectorName} domain '{domain.Domain}'.",
                1);

            var table = CreateTable();
            var loadedRowCount = 0;
            var processedGroupCount = 0;
            var isFirstChunk = true;

            string[] attributes =
            [
                "sAMAccountName",
                "member"
            ];

            await foreach (var groupEntry in client.SearchWithRetryAsync(
                               searchBase,
                               collector.LdapFilter,
                               attributes,
                               cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();

                processedGroupCount++;

                var rowsAdded = await AddGroupRowsAsync(client, table, groupEntry, cancellationToken);
                loadedRowCount += rowsAdded;

                if (table.Rows.Count < IngestionChunkSize)
                    continue;

                await FlushBatchAsync(
                    config,
                    sink,
                    domain,
                    collector,
                    table,
                    collectedAtUtc,
                    isFirstChunk,
                    cancellationToken);

                isFirstChunk = false;
                table = CreateTable();
            }

            if (table.Rows.Count > 0)
            {
                await FlushBatchAsync(
                    config,
                    sink,
                    domain,
                    collector,
                    table,
                    collectedAtUtc,
                    isFirstChunk,
                    cancellationToken);
            }

            Logger.LogStatus(
                $"{Plugin.Name}: Collected {loadedRowCount:N0} {CollectorName} row(s) across {processedGroupCount:N0} group(s) from domain '{domain.Domain}'.",
                1);


            // // --- Start Post-Ingestion Resolution ---
            //
            // // 1. Run the initial SQL-based resolution (clears the cache)
            //
            // if (!string.IsNullOrWhiteSpace(collector.UserResolveProcedure))
            // {
            //     Logger.LogStatus(
            //         $"{Plugin.Name}: Running initial resolution procedure '{collector.UserResolveProcedure}'.", 1);
            //     await sink.ExecuteProcedureAsync(new PipelineRunProcedure
            //     {
            //         ProcedureName = collector.UserResolveProcedure
            //     }, cancellationToken);
            // }
            //
            // // 2. Query for remaining unresolved members
            // if (!string.IsNullOrWhiteSpace(collector.GetUnresolvedUsersProcedure))
            // {
            //     var unresolvedItems = await sink.Operations.QueryProcedureAsync(
            //         new PipelineQueryProcedure { ProcedureName = collector.GetUnresolvedUsersProcedure },
            //         row => new
            //         {
            //             DN = row["DN"] as string,
            //             SID = row["SID"] as string
            //         },
            //         cancellationToken);
            //
            //     if (unresolvedItems.Count > 0)
            //     {
            //         Logger.LogStatus(
            //             $"{Plugin.Name}: Attempting to resolve {unresolvedItems.Count} remaining members via AD/LSA.",
            //             1);
            //         var updates = new List<PipelineUpdateRow>();
            //
            //         foreach (var item in unresolvedItems)
            //         {
            //             string? resolvedUser = null;
            //
            //             if (!string.IsNullOrWhiteSpace(item.DN))
            //             {
            //                 // Resolve Internal Forest Account via DN
            //                 resolvedUser = await ResolveAccountByDnAsync(client, item.DN, cancellationToken);
            //             }
            //             else if (!string.IsNullOrWhiteSpace(item.SID))
            //             {
            //                 // Resolve Foreign Security Principal via SID/LSA
            //                 resolvedUser = ResolveSidViaLsa(item.SID);
            //             }
            //
            //             if (!string.IsNullOrEmpty(resolvedUser))
            //             {
            //                 updates.Add(new PipelineUpdateRow
            //                 {
            //                     // Match by the unique identifier (DN or SID)
            //                     Keys = new Dictionary<string, object> { { "DN", item.DN ?? (object)item.SID! } },
            //                     Values = new Dictionary<string, object> { { "User", resolvedUser } }
            //                 });
            //             }
            //         }
            //
            //         // 3. Batch update the results back to the table
            //         if (updates.Count > 0)
            //         {
            //             await sink.Operations.UpdateRowsAsync(new PipelineUpdateRowsRequest
            //             {
            //                 TableName = collector.IngestionTable,
            //                 Updates = updates
            //             }, cancellationToken);
            //         }
            //     }
            // }
            //
            // // 4. Final Merge to Destination Table
            // if (!string.IsNullOrWhiteSpace(collector.MergeProcedure))
            // {
            //     await sink.Operations.ExecuteProcedureAsync(new PipelineRunProcedure
            //     {
            //         ProcedureName = collector.MergeProcedure
            //     }, cancellationToken);
            // }

            return CollectorExecutionResult.Success(CollectorName);
        }
        catch (Exception ex)
        {
            Logger.LogError(
                $"{Plugin.Name}: {CollectorName} collection failed for domain '{domain.Domain}'.",
                ex);

            return CollectorExecutionResult.Failure(CollectorName, ex);
        }
    }

    private DataTable CreateTable()
    {
        var table = new DataTable(TableName);

        table.Columns.Add("Group", typeof(string));
        table.Columns.Add("User", typeof(string));
        table.Columns.Add("SID", typeof(string));
        table.Columns.Add("DN", typeof(string));

        return table;
    }

    private async Task<int> AddGroupRowsAsync(
        ResilientAdClient client,
        DataTable table,
        SearchResultEntry groupEntry,
        CancellationToken cancellationToken)
    {
        var groupName = AdPropertyConverter.GetString(groupEntry, "sAMAccountName");
        var rowCount = 0;
        var hasMembers = false;

        await foreach (var memberDn in GetAllMembersAsync(client, groupEntry, cancellationToken))
        {
            hasMembers = true;

            var row = table.NewRow();
            row["Group"] = groupName;
            row["User"] = DBNull.Value;
            row["DN"] = memberDn;
            var sid = ExtractSidFromFsp(memberDn);
            row["SID"] = string.IsNullOrWhiteSpace(sid) ? DBNull.Value : sid;

            table.Rows.Add(row);
            rowCount++;
        }

        if (hasMembers)
            return rowCount;

        var placeholder = table.NewRow();
        placeholder["Group"] = groupName;
        placeholder["User"] = "None";
        placeholder["SID"] = "S-1-5-21-0-0-0";
        placeholder["DN"] = string.Empty;
        table.Rows.Add(placeholder);

        return 1;
    }

    private async IAsyncEnumerable<string> GetAllMembersAsync(
        ResilientAdClient client,
        SearchResultEntry groupEntry,
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var memberAttributeName = groupEntry.Attributes.AttributeNames
            .Cast<string>()
            .FirstOrDefault(name => name.StartsWith("member", StringComparison.OrdinalIgnoreCase));

        if (string.IsNullOrWhiteSpace(memberAttributeName))
            yield break;

        var currentEntry = groupEntry;
        var currentAttributeName = memberAttributeName;
        var groupDn = groupEntry.DistinguishedName;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (currentEntry.Attributes.Contains(currentAttributeName))
            {
                foreach (var value in currentEntry.Attributes[currentAttributeName])
                {
                    var memberDn = AdPropertyConverter.GetMemberString(value);
                    if (!string.IsNullOrWhiteSpace(memberDn))
                        yield return memberDn;
                }
            }

            if (!currentAttributeName.Contains(";range=", StringComparison.OrdinalIgnoreCase) ||
                currentAttributeName.EndsWith("*", StringComparison.OrdinalIgnoreCase))
            {
                yield break;
            }

            var dashIndex = currentAttributeName.LastIndexOf('-');
            if (dashIndex < 0)
                yield break;

            if (!int.TryParse(currentAttributeName[(dashIndex + 1)..], out var lastIndex))
                yield break;

            var nextRangeAttribute = $"member;range={lastIndex + 1}-*";
            var request = new SearchRequest(
                groupDn,
                "(objectClass=*)",
                SearchScope.Base,
                nextRangeAttribute);

            var response = client.SendSearchRequest(request);
            if (response.Entries.Count == 0)
                yield break;

            currentEntry = response.Entries[0];
            currentAttributeName = currentEntry.Attributes.AttributeNames
                                       .Cast<string>()
                                       .FirstOrDefault(name =>
                                           name.StartsWith("member", StringComparison.OrdinalIgnoreCase))
                                   ?? string.Empty;

            if (string.IsNullOrWhiteSpace(currentAttributeName))
                yield break;
        }
    }

    private async Task FlushBatchAsync(
        DataSourceConfig config,
        IDataPipelineSink sink,
        AdDomainConfig domain,
        DomainGroupMemberCollectorConfig collector,
        DataTable table,
        DateTime collectedAtUtc,
        bool isFirstChunk,
        CancellationToken cancellationToken)
    {
        var batch = Plugin.CreateBatch(
            config,
            domain,
            table,
            DatasetName,
            collectedAtUtc,
            isFirstChunk: isFirstChunk,
            isLastChunk: false,
            enableMerge: false);

        batch.IngestionTable = collector.IngestionTable;
        batch.TruncateStaging = false;
        batch.TruncateIngestion = isFirstChunk && collector.TruncateIngestion;

        await sink.ProcessAsync(batch, cancellationToken);
    }

    private static bool IsForeignSecurityPrincipal(string memberDn) =>
        memberDn.Contains("CN=ForeignSecurityPrincipals", StringComparison.OrdinalIgnoreCase);

    private static string? ExtractSidFromFsp(string memberDn)
    {
        var match = FspSidRegex.Match(memberDn);
        return match.Success ? match.Groups[1].Value : null;
    }

    private async Task<string?> ResolveAccountByDnAsync(ResilientAdClient client, string dn, CancellationToken ct)
    {
        try
        {
            // Request sAMAccountName and canonicalName to get User and Domain
            var attributes = new[] { "sAMAccountName", "canonicalName" };
            var results = client.SearchWithRetryAsync(dn, "(objectClass=*)", attributes, ct);

            await foreach (var entry in results)
            {
                var sam = AdPropertyConverter.GetString(entry, "sAMAccountName");
                var canonical = AdPropertyConverter.GetString(entry, "canonicalName");

                if (string.IsNullOrEmpty(sam) || string.IsNullOrEmpty(canonical)) continue;

                // Extract NetBIOS domain from first part of canonical name (Domain.com/Users/Name)
                var domain = canonical.Split('/')[0].ToUpper();
                return $"{domain}\\{sam}";
            }
        }
        catch (Exception ex)
        {
            Logger.LogStatus($"Failed to resolve DN '{dn}': {ex.Message}", 2);
        }

        return null;
    }

    private string? ResolveSidViaLsa(string sidString)
    {
        try
        {
            var sid = new SecurityIdentifier(sidString);
            var account = (NTAccount)sid.Translate(typeof(NTAccount));
            return account.Value; // Returns "DOMAIN\User"
        }
        catch
        {
            return null; // Orphaned or unresolvable cross-forest SID
        }
    }
}

internal sealed record AdCollectorDefinition(
    string CollectorName,
    string DatasetName,
    string TableName,
    Func<DomainGroupMemberPluginOptions, DomainGroupMemberCollectorConfig?> Selector);