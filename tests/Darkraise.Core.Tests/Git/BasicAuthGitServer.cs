using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Darkraise.Tests.Git;

// Serves the files under a root over git's dumb HTTP protocol, demanding Basic authentication on every request.
// One request per connection; git copes with "Connection: close".
internal sealed class BasicAuthGitServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly string _root;
    private readonly string _expected;
    private readonly Task _loop;
    private int _authorized;

    public BasicAuthGitServer(string root, string user, string password)
    {
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        _expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}"));
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(AcceptAsync);
    }

    public int Port { get; }

    public int AuthorizedRequests => Volatile.Read(ref _authorized);

    public string Url(string relativePath) => $"http://127.0.0.1:{Port}/{relativePath}";

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _loop.WaitAsync(TimeSpan.FromSeconds(10));
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception exception)
                when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }
            // A listener stopped between two accepts refuses the next one as not listening before it looks at the token.
            catch (InvalidOperationException) when (_stop.IsCancellationRequested)
            {
                return;
            }
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var lines = (await ReadHeaderAsync(stream, _stop.Token)).Split("\r\n");
                var target = lines[0].Split(' ')[1];
                var authorization = lines
                    .Skip(1)
                    .FirstOrDefault(line => line.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase))
                    ?["Authorization:".Length..].Trim();
                if (authorization != _expected)
                {
                    await RespondAsync(stream, "401 Unauthorized", "WWW-Authenticate: Basic realm=\"darkraise\"\r\n", []);
                    return;
                }

                Interlocked.Increment(ref _authorized);
                var file = Path.GetFullPath(Path.Combine(_root, Uri.UnescapeDataString(target.Split('?')[0]).TrimStart('/')));
                if (!file.StartsWith(_root, StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
                {
                    await RespondAsync(stream, "404 Not Found", "", []);
                    return;
                }
                await RespondAsync(stream, "200 OK", "", await File.ReadAllBytesAsync(file));
            }
            catch (Exception exception)
                when (exception is IOException or SocketException or IndexOutOfRangeException or OperationCanceledException)
            {
                // A client that hung up or sent something that is not HTTP.
            }
        }
    }

    private static async Task<string> ReadHeaderAsync(NetworkStream stream, CancellationToken stop)
    {
        var header = new List<byte>();
        var one = new byte[1];
        while (header.Count < 65536 && await stream.ReadAsync(one, stop) == 1)
        {
            header.Add(one[0]);
            if (header.Count >= 4 && header[^4] == '\r' && header[^3] == '\n' && header[^2] == '\r' && header[^1] == '\n')
                break;
        }
        return Encoding.ASCII.GetString(header.ToArray());
    }

    private static async Task RespondAsync(NetworkStream stream, string status, string extraHeaders, byte[] body)
    {
        var head =
            $"HTTP/1.1 {status}\r\n{extraHeaders}Content-Type: application/octet-stream\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
        await stream.WriteAsync(body);
        await stream.FlushAsync();
    }
}
