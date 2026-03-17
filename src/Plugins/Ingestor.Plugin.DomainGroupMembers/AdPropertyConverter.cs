using System.DirectoryServices.Protocols;
using System.Globalization;
using System.Security.Principal;

namespace Ingestor.Plugin.DomainGroupMembers;

internal static class AdPropertyConverter
{
    private static readonly string[] FileTimeAttributes =
    [
        "lastLogonTimestamp",
        "pwdLastSet",
        "lastLogon",
        "lastLogoff",
        "badPasswordTime"
    ];

    private const long RemoteUserMailboxBit = 2147483648L; // 0x80000000

    public static object ReadAttributeValue(SearchResultEntry entry, string attributeName, string? configuredTypeName)
    {
        if (!TryGetRawValue(entry, attributeName, out var rawValue))
            return DBNull.Value;

        var typeName = (configuredTypeName ?? "string").AsSpan().Trim();

        if (typeName.Equals("datetime".AsSpan(), StringComparison.OrdinalIgnoreCase))
            return ToDateTime(attributeName, rawValue);

        if (typeName.Equals("datetimeoffset".AsSpan(), StringComparison.OrdinalIgnoreCase))
            return ToDateTimeOffset(attributeName, rawValue);

        if (typeName.Equals("bool".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            typeName.Equals("boolean".AsSpan(), StringComparison.OrdinalIgnoreCase))
            return ToBoolean(rawValue);

        if (typeName.Equals("int16".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            typeName.Equals("short".AsSpan(), StringComparison.OrdinalIgnoreCase))
            return ToInt16(rawValue);

        if (typeName.Equals("int32".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            typeName.Equals("int".AsSpan(), StringComparison.OrdinalIgnoreCase))
            return ToInt32(rawValue);

        if (typeName.Equals("int64".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            typeName.Equals("long".AsSpan(), StringComparison.OrdinalIgnoreCase))
            return ToInt64(attributeName, rawValue);

        if (typeName.Equals("guid".AsSpan(), StringComparison.OrdinalIgnoreCase))
            return ToGuid(rawValue);

        if (typeName.Equals("double".AsSpan(), StringComparison.OrdinalIgnoreCase))
            return ToDouble(rawValue);

        if (typeName.Equals("decimal".AsSpan(), StringComparison.OrdinalIgnoreCase))
            return ToDecimal(rawValue);

        return attributeName.Equals("objectSid", StringComparison.OrdinalIgnoreCase)
            ? ToSidDbValue(entry)
            : ToStringValue(rawValue);
    }

    public static string GetString(SearchResultEntry entry, string attr)
    {
        if (!TryGetRawValue(entry, attr, out var rawValue))
            return string.Empty;

        return rawValue switch
        {
            string text => text,
            byte[] bytes => System.Text.Encoding.UTF8.GetString(bytes),
            _ => rawValue?.ToString() ?? string.Empty
        };
    }public static string GetMemberString(Object? memberObject)
    {
        
        return memberObject switch
        {
            string text => text,
            byte[] bytes => System.Text.Encoding.UTF8.GetString(bytes),
            _ => memberObject?.ToString() ?? string.Empty
        };
    }

    public static int GetInt32(SearchResultEntry entry, string attr)
    {
        if (!TryGetRawValue(entry, attr, out var rawValue))
            return 0;

        var value = ParseInt64(rawValue);
        return value is >= int.MinValue and <= int.MaxValue
            ? (int)value.Value
            : 0;
    }

    public static long GetInt64(SearchResultEntry entry, string attr)
    {
        if (!TryGetRawValue(entry, attr, out var rawValue))
            return 0;

        return ParseInt64(rawValue) ?? 0;
    }

    public static string GetSid(SearchResultEntry entry)
    {
        if (!TryGetRawValue(entry, "objectSid", out var rawValue) || rawValue is not byte[] sidBytes)
            return string.Empty;

        return new SecurityIdentifier(sidBytes, 0).ToString();
    }

    public static DateTime? GetDateTime(SearchResultEntry entry, string attr)
    {
        if (!TryGetRawValue(entry, attr, out var rawValue))
            return null;

        var value = ToDateTime(attr, rawValue);
        return value is DateTime dateTime ? dateTime : null;
    }

    public static bool? GetBoolean(SearchResultEntry entry, string attr)
    {
        if (!TryGetRawValue(entry, attr, out var rawValue))
            return null;

        var value = ToBoolean(rawValue);
        return value is bool boolean ? boolean : null;
    }

    public static bool? GetEnabled(SearchResultEntry entry)
    {
        if (!TryGetRawValue(entry, "userAccountControl", out var rawValue))
            return null;

        var parsed = ParseInt64(rawValue);
        if (parsed is null || parsed < int.MinValue || parsed > int.MaxValue)
            return null;

        const int accountDisableFlag = 0x0002;
        return (((int)parsed.Value) & accountDisableFlag) == 0;
    }

    public static string? GetMailboxLocation(SearchResultEntry entry)
    {
        if (TryGetRawValue(entry, "msExchHomeServerName", out var homeServerRaw))
        {
            var rawValue = homeServerRaw?.ToString();
            if (!string.IsNullOrWhiteSpace(rawValue))
                return GetServerNameFromDn(rawValue);
        }

        if (TryGetRawValue(entry, "msExchRecipientTypeDetails", out var typeDetailsRaw))
        {
            long typeDetails = ParseInt64(typeDetailsRaw) ?? 0;
            if ((typeDetails & RemoteUserMailboxBit) != 0)
                return "Online";
        }

        return null;
    }
    public static string GetHomedriveServer(SearchResultEntry entry)
    {
        var homeDirectory = GetString(entry, "homeDirectory");
        if (string.IsNullOrWhiteSpace(homeDirectory))
            return string.Empty;

        var normalized = homeDirectory.AsSpan().Trim();
        if (!normalized.StartsWith(@"\\", StringComparison.Ordinal))
            return string.Empty;

        var trimmed = normalized.Slice(2);
        var slashIndex = trimmed.IndexOf('\\');

        if (slashIndex < 0)
            return trimmed.Length == 0 ? string.Empty : trimmed.ToString();

        var server = trimmed.Slice(0, slashIndex);
        return server.Length == 0 ? string.Empty : server.ToString();
    }
    private static bool TryGetRawValue(SearchResultEntry entry, string attr, out object? rawValue)
    {
        rawValue = null;
        if (!entry.Attributes.Contains(attr))
            return false;

        var values = entry.Attributes[attr];
        if (values is null || values.Count == 0)
            return false;

        rawValue = values[0];
        return rawValue is not null;
    }

    private static object ToSidDbValue(SearchResultEntry entry)
    {
        var sid = GetSid(entry);
        return string.IsNullOrWhiteSpace(sid) ? DBNull.Value : sid;
    }

    private static object ToStringValue(object? rawValue)
    {
        return rawValue switch
        {
            null => DBNull.Value,
            byte[] bytes => Convert.ToHexString(bytes),
            string text => string.IsNullOrWhiteSpace(text) ? DBNull.Value : text,
            _ => rawValue.ToString() is { Length: > 0 } text ? text : DBNull.Value
        };
    }

    private static object ToDateTime(string attributeName, object? rawValue)
    {
        if (rawValue is null)
            return DBNull.Value;

        if (rawValue is DateTime dateTime)
            return dateTime;

        if (rawValue is string text)
            return ParseDateTime(attributeName, text);

        var rawText = rawValue.ToString();
        if (string.IsNullOrWhiteSpace(rawText))
            return DBNull.Value;

        return ParseDateTime(attributeName, rawText);
    }

    private static object ParseDateTime(string attributeName, string rawText)
    {
        ReadOnlySpan<char> span = rawText.AsSpan().Trim();

        if (IsFileTimeAttribute(attributeName))
        {
            if (!long.TryParse(span, out var ft) || ft <= 0)
                return DBNull.Value;

            try
            {
                return DateTime.FromFileTimeUtc(ft);
            }
            catch
            {
                return DBNull.Value;
            }
        }

        if (DateTime.TryParseExact(
                span,
                "yyyyMMddHHmmss'.0Z'",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out var generalizedTime))
        {
            return generalizedTime;
        }

        if (DateTime.TryParse(
                span,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out var parsed))
        {
            return parsed;
        }

        return DBNull.Value;
    }

    private static object ToDateTimeOffset(string attributeName, object? rawValue)
    {
        var dateTime = ToDateTime(attributeName, rawValue);
        return dateTime is DateTime parsed
            ? new DateTimeOffset(DateTime.SpecifyKind(parsed, DateTimeKind.Utc))
            : DBNull.Value;
    }

    private static object ToBoolean(object? rawValue)
    {
        if (rawValue is null)
            return DBNull.Value;

        if (rawValue is bool boolean)
            return boolean;

        if (rawValue is string text)
        {
            var span = text.AsSpan().Trim();

            if (bool.TryParse(span, out var parsedBool))
                return parsedBool;

            if (long.TryParse(span, out var parsedLong))
                return parsedLong != 0;

            return DBNull.Value;
        }

        var value = ParseInt64(rawValue);
        return value is null ? DBNull.Value : value.Value != 0;
    }

    private static object ToInt16(object? rawValue)
    {
        var value = ParseInt64(rawValue);
        return value is null || value < short.MinValue || value > short.MaxValue
            ? DBNull.Value
            : (short)value.Value;
    }

    private static object ToInt32(object? rawValue)
    {
        var value = ParseInt64(rawValue);
        return value is null || value < int.MinValue || value > int.MaxValue
            ? DBNull.Value
            : (int)value.Value;
    }

    private static object ToInt64(string attributeName, object? rawValue)
    {
        if (attributeName.Equals("objectSid", StringComparison.OrdinalIgnoreCase))
            return DBNull.Value;

        var value = ParseInt64(rawValue);
        return value ?? (object)DBNull.Value;
    }

    private static object ToGuid(object? rawValue)
    {
        if (rawValue is Guid guid)
            return guid;

        if (rawValue is byte[] bytes && bytes.Length == 16)
            return new Guid(bytes);

        if (rawValue is string text)
        {
            return Guid.TryParse(text.AsSpan().Trim(), out var parsedText)
                ? parsedText
                : DBNull.Value;
        }

        var rawText = rawValue?.ToString();
        if (string.IsNullOrWhiteSpace(rawText))
            return DBNull.Value;

        return Guid.TryParse(rawText.AsSpan().Trim(), out var parsed)
            ? parsed
            : DBNull.Value;
    }

    private static object ToDouble(object? rawValue)
    {
        if (rawValue is null)
            return DBNull.Value;

        if (rawValue is double doubleValue)
            return doubleValue;

        if (rawValue is string text)
        {
            return double.TryParse(text.AsSpan().Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedTextDouble)
                ? parsedTextDouble
                : DBNull.Value;
        }

        var rawText = rawValue.ToString();
        if (string.IsNullOrWhiteSpace(rawText))
            return DBNull.Value;

        return double.TryParse(rawText.AsSpan().Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : DBNull.Value;
    }

    private static object ToDecimal(object? rawValue)
    {
        if (rawValue is null)
            return DBNull.Value;

        if (rawValue is decimal decimalValue)
            return decimalValue;

        if (rawValue is string text)
        {
            return decimal.TryParse(text.AsSpan().Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : DBNull.Value;
        }

        var rawText = rawValue.ToString();
        if (string.IsNullOrWhiteSpace(rawText))
            return DBNull.Value;

        return decimal.TryParse(rawText.AsSpan().Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedDecimal)
            ? parsedDecimal
            : DBNull.Value;
    }

    private static long? ParseInt64(object? rawValue)
    {
        if (rawValue is null)
            return null;

        return rawValue switch
        {
            long longValue => longValue,
            int intValue => intValue,
            short shortValue => shortValue,
            byte byteValue => byteValue,
            string text => long.TryParse(text.AsSpan().Trim(), out var parsed) ? parsed : null,
            _ => long.TryParse(rawValue.ToString(), out var parsed) ? parsed : null
        };
    }

    private static bool IsFileTimeAttribute(string attributeName)
    {
        foreach (var candidate in FileTimeAttributes)
        {
            if (attributeName.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static string GetServerNameFromDn(string dn)
    {
        ReadOnlySpan<char> span = dn.AsSpan();
        int lastSlash = span.LastIndexOf('/');

        if (lastSlash == -1)
            return dn;

        ReadOnlySpan<char> lastSegment = span.Slice(lastSlash + 1);

        if (lastSegment.StartsWith("cn=", StringComparison.OrdinalIgnoreCase))
            return lastSegment.Slice(3).ToString();

        return lastSegment.ToString();
    }
}