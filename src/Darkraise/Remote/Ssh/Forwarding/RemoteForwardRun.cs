using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Remote.Ssh.Forwarding;

// A forward that listens on the server, which opens a channel for each program that connects there (RFC 4254 section 7.1, and
// section 2.4 of OpenSSH's PROTOCOL for sockets). This machine connects to the target.
[Experimental("DRREMOTE001")]
internal sealed class RemoteForwardRun(SshForward forward, ForwardOffers offers, int lastPort)
    : ForwardRun(forward, offers.Channels, lastPort)
{
    // How long the target may take to accept a connection.
    private static readonly TimeSpan DialTime = TimeSpan.FromSeconds(30);

    // How long the server may take to answer that it listens no more. A forward is disposed without a token.
    private static readonly TimeSpan TakingBackTime = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();

    // The last request to listen, which the server may not have answered yet, and where the server listens because of it.
    private Task? _asking;
    private SshForwardAddress? _granted;

    private bool _hasStopped;

    // Nobody waits any more for the answer to that request. What the server still grants is taken back as soon as it says so.
    private bool _isGivenUp;

    // The address as the server is asked for it (RFC 4254 section 7.1): empty for all of them.
    public static string AddressOf(SshForwardAddress address) => address.Host == "*" ? "" : address.Host!;

    // A channel for a program that has connected there. Called on the receiving loop.
    public void Take(SshChannelOffer offer, string originator)
    {
        if (!Forward.Places.Wait(0))
        {
            offer.Refuse(SshChannelOpenFailure.ResourceShortage, "The forward has as many connections as it takes.");
            return;
        }

        var connection = new SshForwardConnection(Forward, originator, Forward.Request.Target);
        if (!TryServe(connection, () => ServeAsync(offer, connection)))
        {
            offer.Refuse(SshChannelOpenFailure.AdministrativelyProhibited, "The forward was stopped.");
        }
    }

    protected override async Task<SshForwardAddress> ListenAsync(SshForwardAddress address)
    {
        Task<ReadOnlyMemory<byte>?> asking;
        lock (_gate)
        {
            if (_hasStopped)
            {
                throw new OperationCanceledException("The forward was stopped.");
            }

            // Without a token: whether anybody waits for it or not, what the server grants has to be known, to be taken back.
            asking = RequestAsync("tcpip-forward", "streamlocal-forward@openssh.com", address, reply => OnReply(address, reply));
            _asking = asking;
        }

        if (await asking.ConfigureAwait(false) is null)
        {
            throw new SshForwardException(
                $"The server does not listen on {ForwardLog.Show(address)}. It gives no reason.",
                SshForwardError.RefusedByServer,
                isTransient: false,
                Channels.Endpoint
            );
        }

        lock (_gate)
        {
            // Nothing is granted when the answer was malformed, and the connection ends with that.
            return _granted
                ?? throw new RemoteProtocolException("The server did not say which port it listens on.", Channels.Endpoint);
        }
    }

    protected override void StopListening()
    {
        lock (_gate)
        {
            if (_hasStopped)
            {
                return;
            }

            _hasStopped = true;
            if (_granted is not null)
            {
                offers.Remove(this, _granted);
            }
        }
    }

    protected override async Task TakeBackAsync()
    {
        Task? asking;
        lock (_gate)
        {
            asking = _asking;
            if (asking is null || (asking.IsCompleted && _granted is null))
            {
                // It was never asked, or has refused.
                return;
            }
        }

        using var limit = new CancellationTokenSource(TakingBackTime, Channels.Time);
        bool isAsked = false;
        try
        {
            // What was not granted yet cannot be taken back.
            await asking.WaitAsync(limit.Token).ConfigureAwait(false);
            SshForwardAddress? granted;
            lock (_gate)
            {
                granted = _granted;
            }

            if (granted is null)
            {
                return;
            }

            isAsked = true;
            if (await CancelAsync(granted).WaitAsync(limit.Token).ConfigureAwait(false) is null)
            {
                ForwardLog.IsKept(Forward, granted, "it refuses to stop");
            }
        }
        catch (OperationCanceledException)
        {
            SshForwardAddress? granted;
            lock (_gate)
            {
                _isGivenUp = true;
                granted = _granted;
            }

            ForwardLog.IsKept(Forward, granted ?? Forward.Request.Listen, "it does not answer");
            if (granted is not null && !isAsked)
            {
                // The answer has come at the last moment.
                _ = CancelAsync(granted);
            }
        }
        catch (Exception)
        {
            // The connection has ended, and what the server listened with has ended with it.
        }
    }

    // On the receiving loop, ahead of the server's next message. So a channel that it opens right behind its answer finds the
    // forward, and one that comes when the forward was stopped meanwhile is known for what it is.
    private void OnReply(SshForwardAddress asked, ReadOnlyMemory<byte>? reply)
    {
        if (reply is not { } body)
        {
            return;
        }

        // Only who asked for port 0 is told a port.
        SshForwardAddress granted = asked is { Path: null, Port: 0 }
            ? WithPort(asked, ForwardMessages.ReadPort(body.Span, Channels.Endpoint))
            : asked;
        bool isGivenUp;
        lock (_gate)
        {
            _granted = granted;
            isGivenUp = _isGivenUp;
            offers.Add(this, granted);
            if (_hasStopped)
            {
                offers.Remove(this, granted);
            }
        }

        if (isGivenUp)
        {
            _ = CancelAsync(granted);
        }
    }

    private Task<ReadOnlyMemory<byte>?> CancelAsync(SshForwardAddress granted) =>
        RequestAsync("cancel-tcpip-forward", "cancel-streamlocal-forward@openssh.com", granted, onReply: null);

    // The two requests about ports have the same fields, and so have those about sockets.
    private Task<ReadOnlyMemory<byte>?> RequestAsync(
        string aboutPort,
        string aboutSocket,
        SshForwardAddress address,
        Action<ReadOnlyMemory<byte>?>? onReply
    )
    {
        using var extra = new WireBuffer();
        if (address.Path is { } path)
        {
            extra.WriteText(path);
        }
        else
        {
            extra.WriteText(AddressOf(address));
            extra.WriteUInt32((uint)address.Port);
        }

        // It has its own copy of the fields when it returns.
        return Channels.RequestAsync(
            address.Path is null ? aboutPort : aboutSocket,
            extra.Memory,
            CancellationToken.None,
            onReply
        );
    }

    // The target is connected to first, so that the server hears whether that works: OpenSSH's then ends the connection of the
    // program at once rather than to open it for nothing.
    private async Task<Exception?> ServeAsync(SshChannelOffer offer, SshForwardConnection connection)
    {
        Socket target;
        try
        {
            target = await DialAsync(Forward.Request.Target!).ConfigureAwait(false);
        }
        catch (OperationCanceledException e)
        {
            offer.Refuse(SshChannelOpenFailure.AdministrativelyProhibited, "The forward was stopped.");
            return e;
        }
        catch (Exception)
        {
            offer.Refuse(SshChannelOpenFailure.ConnectFailed, "The target of the forward cannot be reached.");
            throw;
        }

        if (Aborted.IsCancellationRequested)
        {
            offer.Refuse(SshChannelOpenFailure.AdministrativelyProhibited, "The forward was stopped.");
            ForwardSockets.Reset(target);
            return new OperationCanceledException(Aborted);
        }

        return await ForwardRelay.RunAsync(target, offer.Accept(), connection, Aborted).ConfigureAwait(false);
    }

    private async Task<Socket> DialAsync(SshForwardAddress target)
    {
        RemoteEndpoint? endpoint = target.Host is { } host ? new RemoteEndpoint(host, target.Port) : null;
        using var deadline = new RemoteDeadline(DialTime, RemotePhase.Connecting, endpoint, Channels.Time, Aborted);
        try
        {
            if (endpoint is null)
            {
                return await ConnectAsync(target.Path!, deadline.Token).ConfigureAwait(false);
            }

            var request = new ConnectionRequest(endpoint) { Limits = Channels.Limits, Time = Channels.Time };
            Stream stream = await ConnectionRouteOpener
                .OpenAsync(ConnectionRoute.Direct, request, deadline)
                .ConfigureAwait(false);
            return ((NetworkStream)stream).Socket;
        }
        catch (Exception e) when (deadline.IsExpired)
        {
            throw NotConnected(target, endpoint, "it did not answer within 30 s", isTransient: true, e);
        }
    }

    private static async Task<Socket> ConnectAsync(string path, CancellationToken cancellationToken)
    {
        Socket? socket = null;
        try
        {
            socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), cancellationToken).ConfigureAwait(false);
            return socket;
        }
        catch (Exception e)
        {
            socket?.Dispose();
            string? reason = e switch
            {
                SocketException failure => failure.SocketErrorCode.ToString(),
                ArgumentException => "the path is too long for a socket",
                PlatformNotSupportedException => "this system has no Unix sockets",
                _ => null,
            };
            if (reason is null)
            {
                throw;
            }

            throw NotConnected(SshForwardAddress.UnixSocket(path), endpoint: null, reason, isTransient: e is SocketException, e);
        }
    }

    private static RemoteConnectionException NotConnected(
        SshForwardAddress target,
        RemoteEndpoint? endpoint,
        string reason,
        bool isTransient,
        Exception cause
    ) =>
        new($"Could not connect to {ForwardLog.Show(target)}: {reason}.", isTransient, endpoint, cause)
        {
            Phase = RemotePhase.Connecting,
        };
}
