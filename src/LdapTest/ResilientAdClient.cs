using System.DirectoryServices.Protocols;
using System.Runtime.CompilerServices;

namespace LdapTest;

public class ResilientAdClient
{
    private readonly string _domain;
    private readonly int _port;
    private LdapConnection? _connection;

    public ResilientAdClient(string domain, int port = 3269)
    {
        _domain = domain;
        _port = port;
    }

    private void EnsureConnected()
    {
        if (_connection != null) return;

        var identifier = new LdapDirectoryIdentifier(_domain, _port);
        _connection = new LdapConnection(identifier, null, AuthType.Negotiate);
        _connection.SessionOptions.ProtocolVersion = 3;
        if (_port is 3269 or 636)
        {
            _connection.SessionOptions.SecureSocketLayer = true;
            _connection.SessionOptions.VerifyServerCertificate = (conn, cert) => true;
        }
        _connection.Bind();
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
            var pageControl = new PageResultRequestControl(1000) { Cookie = cookie };
            request.Controls.Add(pageControl);

            SearchResponse response;
            try
            {
                response = await Task.Factory.FromAsync(
                    (cb, state) => _connection!.BeginSendRequest(request, TimeSpan.FromSeconds(30), PartialResultProcessing.NoPartialResultSupport, cb, state),
                    (ar) => (SearchResponse)_connection!.EndSendRequest(ar),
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

            var pagedResponse = (PageResultResponseControl?)response.Controls
                .FirstOrDefault(c => c is PageResultResponseControl);

            cookie = pagedResponse?.Cookie;

            if (cookie == null || cookie.Length == 0)
                yield break;
        }
    }

    private void HandleFailure(Exception ex, int attempt)
    {
        Console.WriteLine($"[Attempt {attempt}] Connection issue: {ex.Message}. Re-establishing...");
        _connection?.Dispose();
        _connection = null;
    }
}