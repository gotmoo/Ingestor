using System.Data;

namespace LdapTest;

using System.DirectoryServices.Protocols;
using System.Text.RegularExpressions;

public class GroupMemberSync
{
    // Regex to extract SID from Foreign Security Principal DNs
    private static readonly Regex FspRegex = new Regex(@"CN=(S-1-5-[\d-]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public async Task SyncGroupsAsync(ResilientAdClient client, string groupFilter, DataTable table, int batchSize)
    {
        // 1. Search for Groups matching the pattern
        var groupStream = client.SearchWithRetryAsync(
            "DC=Anymoo,DC=com", 
            $"(&(objectClass=group)(sAMAccountName={groupFilter}))", 
            new[] { "sAMAccountName", "member" }, 
            CancellationToken.None);

        await foreach (var groupEntry in groupStream)
        {
            string groupSam =  AdPropertyConverter.GetString(groupEntry, "sAMAccountName");
            
            // 2. Fetch all members (handles Range Retrieval for large groups)
            await foreach (string memberRaw in GetAllMembersAsync(client, groupEntry))
            {
                DataRow row = table.NewRow();
                row["Group"] = groupSam;

                if (memberRaw.Contains("ForeignSecurityPrincipals", StringComparison.OrdinalIgnoreCase))
                {
                    // It's an FSP - Extract SID
                    var match = FspRegex.Match(memberRaw);
                    row["Sid"] = match.Success ? match.Groups[1].Value : DBNull.Value;
                    row["DN"] = DBNull.Value;
                }
                else
                {
                    // It's a standard internal DN
                    row["DN"] = memberRaw;
                    row["Sid"] = DBNull.Value;
                }

                table.Rows.Add(row);

                // 3. Batch Flush Logic
                if (table.Rows.Count >= batchSize)
                {
                    //await FlushToDatabase(table);
                }
            }
        }
    }

    internal async IAsyncEnumerable<string> GetAllMembersAsync(ResilientAdClient client, SearchResultEntry entry)
    {
        // Check if we have a ranged attribute (e.g., "member;range=0-1499")
        string memberAttr = entry.Attributes.AttributeNames.Cast<string>()
            .FirstOrDefault(n => n.StartsWith("member", StringComparison.OrdinalIgnoreCase)) ?? "member";

        // If not ranged, just yield the existing members
        if (!memberAttr.Contains(";range="))
        {
            foreach (var m in entry.Attributes[memberAttr]) yield return m.ToString();
            yield break;
        }

        // It's a large group. We need to fetch ranges until we hit the end.
        string currentAttr = memberAttr;
        string groupDn = entry.DistinguishedName;

        while (true)
        {
            foreach (var m in entry.Attributes[currentAttr]) yield return m.ToString();

            if (currentAttr.EndsWith("*")) break; // Final range reached

            // Calculate next range
            int lastDash = currentAttr.LastIndexOf('-');
            if (!int.TryParse(currentAttr.Substring(lastDash + 1), out int lastIndex)) break;

            int nextStart = lastIndex + 1;
            string rangeRequest = $"member;range={nextStart}-*";

            // Manual request for the next range
            var req = new SearchRequest(groupDn, "(objectClass=*)", SearchScope.Base, new[] { rangeRequest });
            //var resp = (SearchResponse)client.SearchWithRetryAsync(req); // Assuming getter for connection

            currentAttr = "";//resp.Entries[0].Attributes.AttributeNames.Cast<string>().First();
            //entry = entry; //resp.Entries[0];
        }
    }
}