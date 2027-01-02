using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Darkraise.Tests.Net;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

// A small internet for an HttpPageNetwork: names, the addresses they have and servers on 127.0.0.1 behind those addresses.
//
//   await using var sites = new PageSites();
//   sites.Serve("wiki.example", ask => PageSites.Reply(200, "text"));      has a public address; tls: true for https
//   sites.Serve("router.example", ..., address: "192.168.0.1")
//   sites.Names["wiki.example"] = [...]                                    other addresses; what nobody serves refuses
//   sites.Network, sites.GetAsync("http://wiki.example/a")                 the network is made at the first use
//   sites.Hold("wiki.example/a.css"), sites.LetGo(...)                     an answer that comes when the test says so
//   sites.Restart()                                                       another network for the same servers
//   sites.Asked, sites.Dialed                                              the requests in their order; the addresses tried
internal sealed class PageSites : IAsyncDisposable
{
    private readonly ConcurrentDictionary<IPAddress, LoopbackServer> _servers = new();
    private HttpPageNetwork? _network;

    public ConcurrentDictionary<string, IPAddress[]> Names { get; } = new();

    public ConcurrentQueue<PageAsk> Asked { get; } = new();

    public ConcurrentQueue<IPEndPoint> Dialed { get; } = new();

    public PageNetworkOptions Options { get; } = new();

    private readonly ConcurrentDictionary<string, TaskCompletionSource> _held = new();

    public TimeProvider Time { get; init; } = TimeProvider.System;

    public bool IsOnline { get; set; } = true;

    public bool TrustsServers { get; init; } = true;

    public IWebProxy Proxy { get; init; } = new WebProxy();

    // Names whose lookup never ends, and is not ended by a cancel either.
    public HashSet<string> Unanswered { get; } = [];

    public List<IPAddress> OwnAddresses { get; } = [];

    public X509Certificate2Collection? Authorities { get; init; }

    // Authorities that the user has added to the system's.
    public X509Certificate2Collection AddedAuthorities { get; } = [];

    // Addresses that never answer a connection.
    public HashSet<IPAddress> Silent { get; } = [];

    public HttpPageNetwork Network =>
        _network ??= new HttpPageNetwork(
            Options,
            new PageNetworkSeams
            {
                Time = Time,
                Resolve = Resolve,
                Connect = ConnectAsync,
                IsOnline = () => IsOnline,
                Trusts = certificate => TrustsServers && certificate.Subject == "CN=127.0.0.1",
                Proxy = Proxy,
                OwnAddresses = () => OwnAddresses,
                Authorities = Authorities,
                IsAddedAuthority = AddedAuthorities.Contains,
            }
        );

    public static byte[] Reply(int status, string body = "", params string[] headers) =>
        Reply(status, Encoding.UTF8.GetBytes(body), headers);

    public static byte[] Reply(int status, byte[] body, params string[] headers)
    {
        var head = new StringBuilder();
        head.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {status} Text\r\nContent-Length: {body.Length}\r\n");
        foreach (string header in headers)
            head.Append(header).Append("\r\n");
        return [.. Encoding.UTF8.GetBytes(head.Append("\r\n").ToString()), .. body];
    }

    public static NetworkInitiator Page(string address, bool isLocal = false) =>
        new(WebOrigin.Of(address), WebOrigin.Of(address), isLocal);

    public LoopbackServer Serve(
        string host,
        Func<PageAsk, byte[]> answer,
        bool tls = false,
        string? address = null,
        X509Certificate2? certificate = null
    ) =>
        Serve(
            host,
            async connection =>
            {
                while (await connection.ReadRequestHeadAsync() is { } head)
                {
                    var ask = new PageAsk(host, head, Encoding.UTF8.GetString(await connection.ReadBodyAsync(head)));
                    Asked.Enqueue(ask);
                    if (_held.TryGetValue(host + ask.Target, out TaskCompletionSource? gate))
                        await gate.Task;
                    await connection.SendAsync(answer(ask));
                }
            },
            tls,
            address,
            certificate: certificate
        );

    public LoopbackServer Serve(
        string host,
        Func<LoopbackConnection, Task> serve,
        bool tls = false,
        string? address = null,
        SslApplicationProtocol? protocol = null,
        X509Certificate2? certificate = null
    )
    {
        var server = new LoopbackServer(serve, tls, protocol, certificate);
        IPAddress place = IPAddress.Parse(
            address ?? string.Create(CultureInfo.InvariantCulture, $"203.0.113.{_servers.Count + 1}")
        );
        Assert.True(_servers.TryAdd(place, server));
        Names.TryAdd(host, [place]);
        return server;
    }

    // The browser ends and starts again: another network, with the same servers.
    public void Restart()
    {
        _network?.Dispose();
        _network = null;
    }

    public void Hold(string place) => _held[place] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public void LetGo(string place) => _held[place].TrySetResult();

    public Task<NetworkResponse> GetAsync(string address, NetworkInitiator? page = null, CancellationToken token = default) =>
        Network.SendAsync(
            new NetworkRequest
            {
                Address = address,
                Destination = page is null ? NetworkDestination.Document : NetworkDestination.Image,
                Initiator = page,
            },
            token
        );

    public async ValueTask DisposeAsync()
    {
        _network?.Dispose();
        foreach (TaskCompletionSource gate in _held.Values)
            gate.TrySetResult();
        foreach (LoopbackServer server in _servers.Values)
            await server.DisposeAsync();
    }

    private Task<IPAddress[]> Resolve(string host, CancellationToken cancellationToken) =>
        Unanswered.Contains(host) ? new TaskCompletionSource<IPAddress[]>().Task
        : Names.TryGetValue(host, out IPAddress[]? addresses) ? Task.FromResult(addresses)
        : Task.FromException<IPAddress[]>(new SocketException((int)SocketError.HostNotFound));

    private async Task<Stream> ConnectAsync(IPEndPoint server, CancellationToken cancellationToken)
    {
        Dialed.Enqueue(server);
        if (Silent.Contains(server.Address))
            await Task.Delay(Timeout.Infinite, cancellationToken);
        return _servers.TryGetValue(server.Address, out LoopbackServer? there)
            ? await PageNetworkSeams.ConnectAsync(new IPEndPoint(IPAddress.Loopback, there.Port), cancellationToken)
            : throw new SocketException((int)SocketError.ConnectionRefused);
    }
}

internal sealed record PageAsk(string Host, string Head, string Body)
{
    public string Method => Head.Split(' ')[0];

    public string Target => Head.Split(' ')[1];

    public string Line => $"{Method} {Target}";

    public string? Header(string name) =>
        Head.Split("\r\n")
            .Where(line => line.StartsWith($"{name}: ", StringComparison.OrdinalIgnoreCase))
            .Select(line => line[(name.Length + 2)..])
            .SingleOrDefault();
}
