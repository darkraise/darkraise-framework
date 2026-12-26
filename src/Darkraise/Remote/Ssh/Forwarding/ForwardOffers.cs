using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Remote.Ssh.Forwarding;

// One SSH connection as its forwards see it, and the channels that its server opens for them (RFC 4254 section 7.2, and section
// 2.4 of OpenSSH's PROTOCOL for sockets). A channel that belongs to no forward which listens on the server is refused, whatever
// else the server says of it: it leads to a program or a machine that only the application has a say about.
[Experimental("DRREMOTE001")]
internal sealed class ForwardOffers
{
    private const string TcpIp = "forwarded-tcpip";
    private const string StreamLocal = "forwarded-streamlocal@openssh.com";

    private readonly ISimpleLogger? _logger;
    private readonly Lock _gate = new();

    // Those that listen, each with what the server was asked to listen on and the port that it uses.
    private readonly List<(RemoteForwardRun Run, SshForwardAddress BoundTo)> _listening = [];

    // What the server was asked to listen on and is not any more. It may have opened channels before it heard of that, and some
    // servers go on for good.
    private readonly HashSet<SshForwardAddress> _stopped = [];

    // The channel types of which one has come that nobody had asked for. A server can send them without end, so only the first
    // of each is a warning.
    private readonly HashSet<string> _warnedOf = [];

    public ForwardOffers(SshChannelMultiplexer channels, ISimpleLogger? logger)
    {
        Channels = channels;
        _logger = logger;
        channels.HandleOffers(TcpIp, OnTcpIp);
        channels.HandleOffers(StreamLocal, OnStreamLocal);
    }

    public SshChannelMultiplexer Channels { get; }

    public void Add(RemoteForwardRun run, SshForwardAddress boundTo)
    {
        lock (_gate)
        {
            _stopped.Remove(boundTo);
            _listening.Add((run, boundTo));
        }
    }

    // From here on its channels are refused.
    public void Remove(RemoteForwardRun run, SshForwardAddress boundTo)
    {
        lock (_gate)
        {
            _listening.Remove((run, boundTo));
            _stopped.Add(boundTo);
        }
    }

    // On the receiving loop, as the next one is.
    private void OnTcpIp(SshChannelOffer offer, ReadOnlySpan<byte> extra)
    {
        (string address, int port, string originator) = ForwardMessages.ReadTcpIp(extra, Channels.Endpoint);
        RemoteForwardRun? run = null;
        bool wasStopped;
        lock (_gate)
        {
            int count = 0;
            string asked = "";
            foreach ((RemoteForwardRun other, SshForwardAddress boundTo) in _listening)
            {
                if (boundTo.Path is null && boundTo.Port == port)
                {
                    count++;
                    run = other;
                    asked = RemoteForwardRun.AddressOf(boundTo);
                }
            }

            // Only with several on the port does it matter what address the server names. OpenSSH names the one that it was asked
            // for, others that on which the program came in.
            if (count > 1)
            {
                run = null;
                foreach ((RemoteForwardRun other, SshForwardAddress boundTo) in _listening)
                {
                    if (boundTo.Path is null && boundTo.Port == port && RemoteForwardRun.AddressOf(boundTo) == address)
                    {
                        run = other;
                        break;
                    }
                }
            }
            else if (run is not null && asked != address && _stopped.Any(IsStoppedOne))
            {
                // One that was stopped may listen on at the server, for the whole network while this one is for the server's own
                // programs. What comes in there is not for the target of this one.
                run = null;
            }

            wasStopped = _stopped.Any(stopped => stopped.Path is null && stopped.Port == port);
        }

        Pass(offer, run, originator, wasStopped, string.Create(CultureInfo.InvariantCulture, $"port {port}"));

        bool IsStoppedOne(SshForwardAddress stopped) =>
            stopped.Path is null && stopped.Port == port && RemoteForwardRun.AddressOf(stopped) == address;
    }

    private void OnStreamLocal(SshChannelOffer offer, ReadOnlySpan<byte> extra)
    {
        string path = ForwardMessages.ReadStreamLocal(extra, Channels.Endpoint);
        RemoteForwardRun? run;
        bool wasStopped;
        lock (_gate)
        {
            run = _listening.Find(other => other.BoundTo.Path == path).Run;
            wasStopped = _stopped.Any(stopped => stopped.Path == path);
        }

        Pass(offer, run, originator: "", wasStopped, $"the socket {RemoteText.EscapeShort(path)}");
    }

    private void Pass(SshChannelOffer offer, RemoteForwardRun? run, string originator, bool wasStopped, string place)
    {
        if (run is not null)
        {
            run.Take(offer, originator);
            return;
        }

        bool isWarning = false;
        if (!wasStopped)
        {
            lock (_gate)
            {
                isWarning = _warnedOf.Add(offer.ChannelType);
            }
        }

        ForwardLog.Unasked(_logger, isWarning ? LogLevel.Warning : LogLevel.Debug, Channels.Endpoint, offer.ChannelType, place);
        offer.Refuse(SshChannelOpenFailure.AdministrativelyProhibited, "No forward listens there.");
    }
}
