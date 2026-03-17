using System.DirectoryServices.Protocols;
using System.Net;
using System.Runtime.CompilerServices;

namespace Ingestor.Plugin.DomainGroupMembers;

internal sealed class ResilientAdClient : IDisposable
{
    private readonly string _server;
    private readonly int _port;
    private readonly bool _useSsl;
    private readonly bool _ignoreCertificateValidationErrors;
    private readonly NetworkCredential? _credential;
    private readonly AuthType _authType;
    private LdapConnection? _connection;

    public ResilientAdClient(
        string server,
        int port,
        bool useSsl,
        bool ignoreCertificateValidationErrors,
        NetworkCredential? credential,
        AuthType authType)
    {
        _server = server;
        _port = port;
        _useSsl = useSsl;
        _ignoreCertificateValidationErrors = ignoreCertificateValidationErrors;
        _credential = credential;
        _authType = authType;
    }

    private void EnsureConnected()
    {
        if (_connection != null)
            return;

        var identifier = new LdapDirectoryIdentifier(_server, _port);
        _connection = new LdapConnection(identifier, _credential, _authType);
        _connection.SessionOptions.ProtocolVersion = 3;
        _connection.SessionOptions.ReferralChasing = ReferralChasingOptions.None;

        if (_useSsl)
        {
            _connection.SessionOptions.SecureSocketLayer = true;

            if (_ignoreCertificateValidationErrors)
            {
                _connection.SessionOptions.VerifyServerCertificate = static (_, _) => true;
            }
        }

        _connection.Bind();
    }

    public async Task<string> DiscoverDefaultNamingContextAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        EnsureConnected();

        var request = new SearchRequest(
            null,
            "(objectClass=*)",
            SearchScope.Base,
            "defaultNamingContext");

        var response = await Task.Factory.FromAsync(
            (cb, state) => _connection!.BeginSendRequest(
                request,
                TimeSpan.FromSeconds(30),
                PartialResultProcessing.NoPartialResultSupport,
                cb,
                state),
            ar => (SearchResponse)_connection!.EndSendRequest(ar),
            null);

        if (response.Entries.Count == 0 ||
            !response.Entries[0].Attributes.Contains("defaultNamingContext") ||
            response.Entries[0].Attributes["defaultNamingContext"].Count == 0)
        {
            throw new InvalidOperationException("Unable to discover defaultNamingContext from RootDSE.");
        }

        return response.Entries[0].Attributes["defaultNamingContext"][0]?.ToString()
               ?? throw new InvalidOperationException("RootDSE defaultNamingContext was empty.");
    }

    public async IAsyncEnumerable<SearchResultEntry> SearchWithRetryAsync(
        string searchBase,
        string ldapFilter,
        string[] attributes,
        [EnumeratorCancellation] CancellationToken ct)
    {
        byte[]? cookie = null;
        int attempt = 0;
        const int maxRetries = 5;

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            EnsureConnected();

            var request = new SearchRequest(searchBase, ldapFilter, SearchScope.Subtree, attributes);
            var pageControl = new PageResultRequestControl(1000)
            {
                Cookie = cookie,
                IsCritical = true
            };
            request.Controls.Add(pageControl);

            SearchResponse response;
            try
            {
                response = await Task.Factory.FromAsync(
                    (cb, state) => _connection!.BeginSendRequest(
                        request,
                        TimeSpan.FromSeconds(30),
                        PartialResultProcessing.NoPartialResultSupport,
                        cb,
                        state),
                    ar => (SearchResponse)_connection!.EndSendRequest(ar),
                    null);

                attempt = 0;
            }
            catch (Exception ex) when (attempt < maxRetries)
            {
                attempt++;
                HandleFailure(ex, attempt);
                await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt)), ct);
                continue;
            }

            foreach (SearchResultEntry entry in response.Entries)
            {
                yield return entry;
            }

            var pagedResponse = response.Controls
                .OfType<PageResultResponseControl>()
                .FirstOrDefault();

            cookie = pagedResponse?.Cookie;

            if (cookie == null || cookie.Length == 0)
                yield break;
        }
    }

    public SearchResponse SendSearchRequest(SearchRequest request)
    {
        EnsureConnected();
        return (SearchResponse)_connection!.SendRequest(request);
    }

    private void HandleFailure(Exception ex, int attempt)
    {
        Console.WriteLine($"[Attempt {attempt}] LDAP issue on '{_server}:{_port}': {ex.Message}. Reconnecting...");
        _connection?.Dispose();
        _connection = null;
    }

    public void Dispose()
    {
        _connection?.Dispose();
        _connection = null;
    }
}