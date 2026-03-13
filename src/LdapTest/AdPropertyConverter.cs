using System.DirectoryServices.Protocols;
using System.Security.Principal;

namespace LdapTest;

public static class AdPropertyConverter
{
    public static string GetString(SearchResultEntry entry, string attr) =>
        entry.Attributes.Contains(attr) ? (string)entry.Attributes[attr][0] : string.Empty;

    public static int GetInt32(SearchResultEntry entry, string attr) =>
        entry.Attributes.Contains(attr) ? int.Parse((string)entry.Attributes[attr][0]) : 0;

    public static long GetInt64(SearchResultEntry entry, string attr) =>
        entry.Attributes.Contains(attr) ? long.Parse((string)entry.Attributes[attr][0]) : 0;

 

    public static string GetSid(SearchResultEntry entry)
    {
        if (!entry.Attributes.Contains("objectSid")) return string.Empty;
        byte[] sidBytes = (byte[])entry.Attributes["objectSid"][0];
        return new SecurityIdentifier(sidBytes, 0).ToString();
    }

    public static DateTime? GetDateTime(SearchResultEntry entry, string attr)
    {
        if (!entry.Attributes.Contains(attr)) return null;

        // LDAP attributes are returned as byte[] or string. 
        // For these dates, they arrive as strings.
        string raw = (string)entry.Attributes[attr][0];
        var span = raw.AsSpan();

        // 1. Try FileTime (pwdLastSet, lastLogonTimestamp)
        // These are 18-digit numbers like 133221234000000000
        if (span.Length >= 17 && long.TryParse(span, out long ft))
        {
            // AD uses 0 to represent "Password Must Change" or "Never"
            if (ft <= 0) return null;
            return DateTime.FromFileTime(ft);
        }

        // 2. Try GeneralizedTime (whenCreated)
        // Format: 20240313142013.0Z
        if (DateTime.TryParseExact(span, "yyyyMMddHHmmss'.0Z'",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal, out var dt))
        {
            return dt;
        }

        return null;
    }

    private const long RemoteUserMailboxBit = 2147483648; // 0x80000000

    public static string? GetMailboxLocation(SearchResultEntry entry)
    {
        // 1. Check for On-Prem Path first (Highest Priority)
        if (entry.Attributes.Contains("msExchHomeServerName"))
        {
            var rawValue = entry.Attributes["msExchHomeServerName"][0].ToString();
            if (!string.IsNullOrWhiteSpace(rawValue))
                return GetServerNameFromDn(rawValue);
        }

        // 2. Check for Remote User Mailbox Bit (2^31)
        if (entry.Attributes.Contains("msExchRecipientTypeDetails"))
        {
            // Use our fast Int64 parser
            long typeDetails = GetInt64(entry, "msExchRecipientTypeDetails");

            // "Is the 2147483648 bit turned on?"
            if ((typeDetails & 2147483648L) != 0)
            {
                return "Online";
            }
        }

        return null; // No mailbox detected
    }

    private static string GetServerNameFromDn(string dn)
    {
        // Example DN: /o=Org/ou=Group/cn=Configuration/cn=Servers/cn=MAIL01
        // We want 'MAIL01' without allocating substrings for every segment.
        ReadOnlySpan<char> span = dn.AsSpan();
        int lastSlash = span.LastIndexOf('/');

        if (lastSlash == -1) return dn;

        ReadOnlySpan<char> lastSegment = span.Slice(lastSlash + 1);

        // Remove "cn=" prefix if present
        if (lastSegment.StartsWith("cn=", StringComparison.OrdinalIgnoreCase))
        {
            return lastSegment.Slice(3).ToString();
        }

        return lastSegment.ToString();
    }
}