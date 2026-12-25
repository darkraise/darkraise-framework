using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Remote.Ssh.Forwarding;

// A forward that listens on this machine: a local one, whose request names the target, or a dynamic one, where each program
// does. The server connects to the target (RFC 4254 section 7.2, and section 2.4 of OpenSSH's PROTOCOL for sockets).
[Experimental("DRREMOTE001")]
internal sealed class LocalForwardRun(SshForward forward, SshChannelMultiplexer channels, int lastPort)
    : ForwardRun(forward, channels, lastPort)
{
    // A program that asks for a target has so long, from the moment it was taken.
    private static readonly TimeSpan HandshakeTime = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private readonly List<Socket> _listeners = [];
    private bool _hasStopped;

    protected override async Task<SshForwardAddress> ListenAsync(SshForwardAddress address)
    {
        try
        {
            // Not under the lock: a lookup takes its time.
            IPAddress[] addresses = address.Host is { } host
                ? await ForwardBinder.ResolveAsync(host, Dns.GetHostAddressesAsync, Aborted).ConfigureAwait(false)
                : [];
            Socket[] listeners;
            lock (_gate)
            {
                if (_hasStopped)
                {
                    throw new OperationCanceledException("The forward was stopped.");
                }

                // Under the lock, so that whoever closes the forward meanwhile finds a socket to close or none that will be.
                if (address.Path is { } path)
                {
                    _listeners.Add(ForwardBinder.Listen(path, Forward.Request.ReplaceSocketFile));
                }
                else
                {
                    _listeners.AddRange(ForwardBinder.Listen(addresses, address.Port));
                    address = WithPort(address, ForwardBinder.PortOf(_listeners[0]));
                }

                listeners = [.. _listeners];
            }

            foreach (Socket listener in listeners)
            {
                TryRun(() => AcceptAsync(listener));
            }

            return address;
        }
        catch (Exception e) when (e is not (OperationCanceledException or SshForwardException))
        {
            throw CannotListen(address, e);
        }
    }

    protected override void StopListening()
    {
        lock (_gate)
        {
            _hasStopped = true;
            foreach (Socket listener in _listeners)
            {
                listener.Dispose();
            }

            _listeners.Clear();
        }
    }

    // The code of a SOCKS5 reply to a program whose target the server did not connect to (RFC 1928 section 6).
    private static byte ReplyTo(SshChannelOpenFailure? refusal) =>
        refusal switch
        {
            // Not allowed by the ruleset.
            SshChannelOpenFailure.AdministrativelyProhibited => 2,

            // Host unreachable.
            SshChannelOpenFailure.ConnectFailed => 4,

            // General failure.
            _ => 1,
        };

    private async Task AcceptAsync(Socket listener)
    {
        SocketException? error = await ForwardAcceptLoop
            .RunAsync(listener.AcceptAsync, Forward.Places, Take, Channels.Time, Aborted)
            .ConfigureAwait(false);
        if (error is not null)
        {
            // Nothing happens when that was because the forward has closed it.
            Forward.OnFailed(this, CannotListen(Forward.Request.Listen, error));
        }
    }

    private void Take(Socket program)
    {
        ForwardSockets.SendAtOnce(program);
        IPEndPoint? originator = ForwardSockets.OriginatorOf(program);
        var connection = new SshForwardConnection(Forward, originator?.ToString() ?? "", Forward.Request.Target);
        bool isTaken = TryServe(
            connection,
            connection.Target is { } target
                ? () => ServeAsync(program, originator, connection, target)
                : () => ServeSocksAsync(program, originator, connection)
        );
        if (!isTaken)
        {
            ForwardSockets.Reset(program);
        }
    }

    // The program's data is not read before the channel is open. A program whose connection is refused is reset, for its
    // connection was open already and an end in order would be an empty answer of the target.
    private async Task<Exception?> ServeAsync(
        Socket program,
        IPEndPoint? originator,
        SshForwardConnection connection,
        SshForwardAddress target
    )
    {
        using CancellationTokenRegistration reset = ForwardSockets.ResetWhen(program, Aborted);
        SshChannel channel;
        try
        {
            channel = await OpenChannelAsync(originator, target).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            ForwardSockets.Reset(program);
            if (e is SshChannelException)
            {
                throw;
            }

            // The SSH connection has ended or the forward was stopped, which the application hears of otherwise.
            return e;
        }

        return await ForwardRelay.RunAsync(program, channel, connection, Aborted).ConfigureAwait(false);
    }

    private async Task<Exception?> ServeSocksAsync(Socket program, IPEndPoint? originator, SshForwardConnection connection)
    {
        using CancellationTokenRegistration reset = ForwardSockets.ResetWhen(program, Aborted);
        SshChannel? channel = null;

        // The application hears of it: the program asked for something that this is not, or the server refused its target.
        RemoteException? refusal = null;
        try
        {
            using var stream = new NetworkStream(program, ownsSocket: false);
            SshForwardAddress target = await ReadTargetAsync(stream).ConfigureAwait(false);
            connection.Target = target;
            byte code = 0;
            try
            {
                channel = await OpenChannelAsync(originator, target).ConfigureAwait(false);
            }
            catch (SshChannelException e)
            {
                refusal = e;
                code = ReplyTo(e.Reason);
            }

            byte[] reply = new byte[Socks5Handshake.ReplyLength];
            Socks5Handshake.WriteReply(reply, code);
            await stream.WriteAsync(reply, Aborted).ConfigureAwait(false);
        }
        catch (SshForwardException e)
        {
            // The handshake has answered it.
            refusal = e;
        }
        catch (Exception e)
        {
            // The program has left, takes too long, or is cut off.
            channel?.Close();
            ForwardSockets.Reset(program);
            return refusal is null ? e : throw refusal;
        }

        if (channel is not null)
        {
            return await ForwardRelay.RunAsync(program, channel, connection, Aborted).ConfigureAwait(false);
        }

        await ForwardSockets.CloseAsync(program, Channels.Time, Aborted).ConfigureAwait(false);
        throw refusal!;
    }

    // The target that the program asks for. One that takes too long gets a RemoteTimeoutException, of which nobody but the log
    // hears.
    private async Task<SshForwardAddress> ReadTargetAsync(NetworkStream stream)
    {
        using var deadline = new RemoteDeadline(
            HandshakeTime,
            RemotePhase.ProxyHandshake,
            endpoint: null,
            Channels.Time,
            Aborted
        );
        try
        {
            return await Socks5Handshake.ReadRequestAsync(stream, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException e)
        {
            throw deadline.Translate(e);
        }
    }

    private Task<SshChannel> OpenChannelAsync(IPEndPoint? originator, SshForwardAddress target)
    {
        string type;
        using var extra = new WireBuffer();
        if (target.Path is { } path)
        {
            // Behind the path stand two fields that OpenSSH has reserved.
            type = "direct-streamlocal@openssh.com";
            extra.WriteText(path);
            extra.WriteText("");
            extra.WriteUInt32(0);
        }
        else
        {
            (string address, int port) = ForwardSockets.Describe(originator);
            type = "direct-tcpip";
            extra.WriteText(target.Host!);
            extra.WriteUInt32((uint)target.Port);
            extra.WriteText(address);
            extra.WriteUInt32((uint)port);
        }

        // The forward has a place for the program, but the channel of the one before may still wait for the server's CLOSE, and
        // shells and commands hold channels too. The fields are copied before the call returns.
        string what = $"a tunnel to {ForwardLog.Show(target)}";
        return Channels.OpenInTurnAsync(type, what, extra.Memory, SshErrorOutput.Discard, sink: null, Aborted);
    }

    // A port in use may be free again in a moment. The other reasons stay until somebody does something about them.
    private static SshForwardException CannotListen(SshForwardAddress address, Exception error)
    {
        string reason = error switch
        {
            SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse } when address.Path is not null =>
                "a file is there already",
            SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse } => "the port is in use",
            SocketException failure => failure.SocketErrorCode.ToString(),
            ArgumentException when address.Path is not null => "the path is too long for a socket",
            PlatformNotSupportedException => "this system has no Unix sockets",
            _ => error.GetType().Name,
        };
        return new SshForwardException(
            $"This machine cannot listen on {ForwardLog.Show(address)}: {reason}.",
            SshForwardError.CannotListen,
            isTransient: address.Path is null && error is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse },
            innerException: error
        );
    }
}
