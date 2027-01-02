using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Unicode;

namespace Darkraise.Web.Networking;

// Sends one step. There are two clients, whose connections never mix: one connects to the internet alone and the other to the
// local network alone. So a connection says where its answers come from, and a request that must not reach the local network
// never finds a connection to it that another one has opened.
public sealed partial class HttpPageNetwork
{
    private const int MaxProxies = 16;
    private const int BodyPart = 64 * 1024;

    // As many as Chrome has connections. Those that are kept open for the next request come on top of them.
    private const int MaxRequests = 256;
    private const int RequestsPerSite = 128;
    private const int RequestsOfUser = 32;
    private const int MaxConnections = 512;

    private static readonly HttpRequestOptionsKey<PageExchange> ExchangeKey = new("Darkraise.PageExchange");

    private static readonly UriCreationOptions AsWritten = new() { DangerousDisablePathAndQueryCanonicalization = true };

    private readonly PageDialer _dialer;
    private readonly PageConnections _connections;
    private readonly SharedPlaces _requests = new(MaxRequests, RequestsPerSite, RequestsOfUser);
    private readonly HttpMessageInvoker _internet;
    private readonly HttpMessageInvoker _localNetwork;
    private readonly Dictionary<Uri, HttpMessageInvoker> _proxies = [];

    private async Task<StepAnswer> SendAsync(PageStep step, List<NetworkHeader> headers, PageExchange exchange)
    {
        IDisposable? place = null;
        try
        {
            exchange.Queue();
            place = await _requests.EnterAsync(exchange.Site, exchange.Token).ConfigureAwait(false);
            StepAnswer answer = await SendInPlaceAsync(step, headers, exchange).ConfigureAwait(false);
            answer.Place = place;
            place = null;
            return answer;
        }
        catch (OperationCanceledException)
        {
            exchange.ThrowIfCancelled();
            throw PageFault.TimedOut(step.Host);
        }
        finally
        {
            place?.Dispose();
        }
    }

    private async Task<StepAnswer> SendInPlaceAsync(PageStep step, List<NetworkHeader> headers, PageExchange exchange)
    {
        if (!Uri.TryCreate(step.Text, in AsWritten, out Uri? address))
            throw new PageNetworkException(NetworkFailure.RefusedAddress, "The address is not a valid one.");
        NetworkInitiator? page = step.Request.Initiator;
        bool mayReachLocal = MayReachLocalNetwork(step);
        if (_options.UseProxy && ProxyFor(address) is { } proxy)
        {
            PageDialer.NamedPlace place = await _dialer
                .PlaceAsync(address.IdnHost, exchange.Site, exchange.Token)
                .ConfigureAwait(false);
            // The proxy does not say which side a server is on: one that may be local and that the user opened may lead on to
            // itself, as most do from http to https.
            bool isItself = step is { Request.Initiator: null, LocalStart: not null, HasLeftHost: false };
            if (place.MayBeLocal && !mayReachLocal && !isItself)
                throw PageFault.RefusedLocal(step.Host);
            StepAnswer answer = await SendAsync(proxy, place.IsLocal, address, step, headers, exchange).ConfigureAwait(false);
            answer.MayBeLocal = place.MayBeLocal;
            return answer;
        }
        if (!mayReachLocal)
            return await SendAsync(_internet, false, address, step, headers, exchange).ConfigureAwait(false);
        // The likelier side first; the other one when the server is not there.
        bool isLocal = page is { IsLocalNetwork: true } && page.Origin.Host == step.Origin.Host;
        try
        {
            return await SendAsync(ClientOf(isLocal), isLocal, address, step, headers, exchange).ConfigureAwait(false);
        }
        catch (PageNetworkException fault) when (fault.HasOtherSide)
        {
            return await SendAsync(ClientOf(!isLocal), !isLocal, address, step, headers, exchange).ConfigureAwait(false);
        }
    }

    // What the user opens may be there, but not where a server of the internet sends it on to: the user has not seen that
    // address. The way back to the local server that the user opened is free, for one that signs in on the internet.
    private bool MayReachLocalNetwork(PageStep step) =>
        step.Request.Initiator is { } page
            ? page.IsLocalNetwork || _allowed.ContainsKey(page.Origin)
            : !step.IsSentByInternet || step.Origin.Equals(step.LocalStart);

    private HttpMessageInvoker ClientOf(bool isLocal) => isLocal ? _localNetwork : _internet;

    /// <exception cref="PageNetworkException">There is no answer.</exception>
    private async Task<StepAnswer> SendAsync(
        HttpMessageInvoker client,
        bool isLocal,
        Uri address,
        PageStep step,
        List<NetworkHeader> headers,
        PageExchange exchange
    )
    {
        using var request = new HttpRequestMessage(new HttpMethod(step.Method), address)
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            Content = step.Body is { } body ? new SentBody(body, exchange, step.Request.BodySent) : null,
        };
        request.Options.Set(ExchangeKey, exchange);
        foreach (NetworkHeader header in headers)
            if (!request.Headers.TryAddWithoutValidation(header.Name, header.Value))
                request.Content?.Headers.TryAddWithoutValidation(header.Name, header.Value);
        HttpResponseMessage? response = null;
        try
        {
            exchange.Queue();
            HeadMender.BeginRequest();
            response = await client.SendAsync(request, exchange.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.SwitchingProtocols)
                throw new PageNetworkException(
                    NetworkFailure.BadAnswer,
                    $"{PageFault.Named(step.Host)} gave an answer that is not valid."
                );
            StepAnswer answer = await ReadAsync(response, step, isLocal, exchange).ConfigureAwait(false);
            response = null;
            return answer;
        }
        catch (Exception error)
        {
            exchange.ThrowIfCancelled();
            throw exchange.IsTimedOut ? PageFault.TimedOut(step.Host) : PageFault.Of(error, step.Host);
        }
        finally
        {
            exchange.Answered();
            response?.Dispose();
        }
    }

    private async Task<StepAnswer> ReadAsync(HttpResponseMessage response, PageStep step, bool isLocal, PageExchange exchange)
    {
        List<NetworkHeader> headers = [];
        List<string> cookies = [];
        int status = (int)response.StatusCode;
        bool hasBody = step.Method != "HEAD" && status is not (204 or 304);
        // Where such a body ends is a guess, and what follows it would be taken for the next answer of the connection.
        if (
            hasBody
            && response.Headers.TransferEncodingChunked != true
            && response.Content.Headers.NonValidated.TryGetValues("Content-Length", out HeaderStringValues lengths)
            && lengths.Distinct(StringComparer.Ordinal).Skip(1).Any()
        )
            throw new PageNetworkException(NetworkFailure.BadAnswer, "The answer has more than one length.");
        IReadOnlyList<string> layers =
            hasBody && response.Content.Headers.NonValidated.TryGetValues("Content-Encoding", out HeaderStringValues encodings)
                ? ContentCoding.LayersOf(encodings)
                : [];
        foreach (HttpHeaders group in (ReadOnlySpan<HttpHeaders>)[response.Headers, response.Content.Headers])
        foreach ((string name, HeaderStringValues values) in group.NonValidated)
        foreach (string value in values)
            if (name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
                cookies.Add(value);
            // What says how the body was sent is not true of the one that is given on.
            else if (
                !name.Equals("Set-Cookie2", StringComparison.OrdinalIgnoreCase)
                && (layers.Count == 0 || name.ToUpperInvariant() is not ("CONTENT-ENCODING" or "CONTENT-LENGTH"))
            )
                headers.Add(
                    new NetworkHeader(
                        name,
                        name.Equals("Location", StringComparison.OrdinalIgnoreCase) ? LocationOf(value) : value
                    )
                );
        Stream body = await response.Content.ReadAsStreamAsync(exchange.Token).ConfigureAwait(false);
        return new StepAnswer(ContentCoding.Undo(body, layers, _options.FreeUnpackedBytes, step.Host), response)
        {
            Status = status,
            // HTTP/2 has none, and the message then makes one up.
            StatusText = response.Version.Major < 2 ? response.ReasonPhrase ?? "" : "",
            Headers = headers,
            Cookies = cookies,
            // Such an answer tells the length of a body that it does not have.
            Length =
                !hasBody ? 0
                : layers.Count > 0 ? null
                : response.Content.Headers.ContentLength,
            IsLocalNetwork = isLocal,
            MayBeLocal = isLocal,
        };
    }

    // The bytes of the header, one in each character: UTF-8, or those of an older encoding, which the server wants back as they are.
    private static string LocationOf(string value)
    {
        if (Ascii.IsValid(value))
            return value;
        byte[] bytes = Encoding.Latin1.GetBytes(value);
        if (Utf8.IsValid(bytes))
            return Encoding.UTF8.GetString(bytes);
        var text = new StringBuilder();
        foreach (byte one in bytes)
            if (one < 0x80)
                text.Append((char)one);
            else
                text.Append('%').Append(one.ToString("X2", CultureInfo.InvariantCulture));
        return text.ToString();
    }

    // Null for no proxy. A client belongs to one proxy that was asked for once, so that a change of the system's settings
    // between this look and the sending does not make it connect to a server without the checks.
    private HttpMessageInvoker? ProxyFor(Uri address)
    {
        // Another computer has another localhost, and another cable.
        if (
            LocalNetwork.IsThisComputer(address.IdnHost)
            || IPAddress.TryParse(address.IdnHost, out IPAddress? number) && LocalNetwork.IsLinkLocal(number)
        )
            return null;
        IWebProxy system = _seams.Proxy ?? HttpClient.DefaultProxy;
        if (system.IsBypassed(address) || system.GetProxy(address) is not { } proxy || proxy == address)
            return null;
        lock (_proxies)
        {
            _ended.Token.ThrowIfCancellationRequested();
            if (_proxies.TryGetValue(proxy, out HttpMessageInvoker? client))
                return client;
            if (_proxies.Count == MaxProxies)
                throw new PageNetworkException(NetworkFailure.ConnectionFailed, "This computer names too many proxy servers.");
            return _proxies[proxy] = CreateClient(NetworkSide.Either, new WebProxy(proxy) { Credentials = system.Credentials });
        }
    }

    private void DisposeProxies()
    {
        lock (_proxies)
            foreach (HttpMessageInvoker client in _proxies.Values)
                client.Dispose();
    }

    private HttpMessageInvoker CreateClient(NetworkSide side, WebProxy? proxy = null) =>
        new(
            new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = proxy is not null,
                Proxy = proxy,
                // For what the limits of its parts leave: the queue for a lookup, the connection, and the first word of a secure
                // server have the option's time each.
                ConnectTimeout = Longer(_options.ConnectTimeout),
                MaxConnectionsPerServer = _options.MaxConnectionsPerServer,
                MaxResponseHeadersLength = _options.MaxHeaderKiB,
                // A name may lead elsewhere later.
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                // Or .NET adds the headers of a trace, which are no business of a web server.
                ActivityHeadersPropagator = null,
                ConnectCallback = async (context, token) => await ConnectAsync(context, side, token).ConfigureAwait(false),
                PlaintextStreamFilter = async (context, token) =>
                {
                    // What goes through the tunnel of a proxy is no answer.
                    if (context.InitialRequestMessage.Method == HttpMethod.Connect)
                        return context.PlaintextStream;
                    if (side != NetworkSide.LocalNetwork)
                        await CheckRevocationAsync(context.PlaintextStream, token).ConfigureAwait(false);
                    return context.NegotiatedHttpVersion.Major < 2
                        ? new HeadMender(context.PlaintextStream, _options.MaxHeaderKiB * 1024)
                        : context.PlaintextStream;
                },
                SslOptions = new SslClientAuthenticationOptions
                {
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    CertificateChainPolicy = CreateChainPolicy(),
                    RemoteCertificateValidationCallback = CheckCertificate,
                },
                RequestHeaderEncodingSelector = static (name, request) =>
                {
                    // Called when the headers are written: the request has its connection, and the server's time begins.
                    if (request.Options.TryGetValue(ExchangeKey, out PageExchange? exchange))
                        exchange.Sent();
                    return name.Equals("Cookie", StringComparison.OrdinalIgnoreCase) ? Encoding.UTF8 : Encoding.Latin1;
                },
                ResponseHeaderEncodingSelector = static (name, _) =>
                    name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase) ? Encoding.UTF8 : Encoding.Latin1,
            }
        );

    private static TimeSpan Longer(TimeSpan limit) => limit < TimeSpan.FromDays(1) ? limit * 3 : limit;

    private async Task<Stream> ConnectAsync(SocketsHttpConnectionContext context, NetworkSide side, CancellationToken token)
    {
        (string host, int port) = (context.DnsEndPoint.Host, context.DnsEndPoint.Port);
        HttpRequestMessage request = context.InitialRequestMessage;
        string? site = request.Options.TryGetValue(ExchangeKey, out PageExchange? exchange) ? exchange.Site : null;
        PageConnection connection = _connections.Add(site ?? host);
        try
        {
            await connection
                .OpenAsync(host, either => _dialer.DialAsync(host, port, side, site, either), token)
                .ConfigureAwait(false);
            if (request.RequestUri?.Scheme == Uri.UriSchemeHttps)
                connection.LimitFirstRead(host, _options.ConnectTimeout);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    // A certificate names addresses at which its issuer and its revocation are found. To fetch from there would let any server
    // make this computer ask any other one, in the local network too. Once the system trusts it, an authority has signed those
    // addresses, and CheckRevocationAsync asks them.
    private X509ChainPolicy CreateChainPolicy()
    {
        var policy = new X509ChainPolicy { DisableCertificateDownloads = true, RevocationMode = X509RevocationMode.NoCheck };
        policy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
        if (_seams.Authorities is { } authorities)
        {
            policy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            policy.CustomTrustStore.AddRange(authorities);
        }
        return policy;
    }

    private bool CheckCertificate(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        var known = certificate as X509Certificate2;
        bool isTrusted = errors == SslPolicyErrors.None || known is not null && _seams.Trusts?.Invoke(known) == true;
        // Thrown and not returned: the transport passes an exception on, and would say of a false only that it was one.
        if (!isTrusted)
            throw new PageNetworkException(
                NetworkFailure.Certificate,
                CertificateFault.Of(((SslStream)sender).TargetHostName, known, errors, chain, _seams.Time.GetLocalNow().DateTime)
            );
        if (errors == SslPolicyErrors.None)
            Keep((SslStream)sender, chain);
        return isTrusted;
    }

    // A body whose sending keeps the server's time from running out.
    private sealed class SentBody(ReadOnlyMemory<byte> body, PageExchange exchange, Action<long>? told) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken
        )
        {
            for (int at = 0; at < body.Length; at += BodyPart)
            {
                ReadOnlyMemory<byte> part = body.Slice(at, Math.Min(BodyPart, body.Length - at));
                await stream.WriteAsync(part, cancellationToken).ConfigureAwait(false);
                exchange.Sent();
                told?.Invoke(at + part.Length);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = body.Length;
            return true;
        }
    }
}
