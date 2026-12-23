using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Testing;

// The connection protocol from the server's side (RFC 4254): the channels, the requests on them and those of the connection,
// and the programs. The receiving loop alone calls it, but for OpenSessions.
// A channel that is not open has no messages: a client that names one has broken the protocol, because it says nothing of a
// channel once it has sent its CLOSE.
[Experimental("DRREMOTE001")]
internal sealed class SshServerPeerChannels(
    SshServerPeerOptions options,
    SshServerPeerSender sender,
    Action<Exception> programFailed
)
{
    private const uint AdministrativelyProhibited = 1;
    private const uint ConnectFailed = 2;
    private const uint UnknownChannelType = 3;
    private const uint ResourceShortage = 4;

    private readonly Dictionary<uint, PeerChannel> _channels = [];

    // Far from the numbers that a client counts with, so that one which takes its own number for ours names no channel.
    private uint _nextNumber = 1_000_000;
    private int _openSessions;

    // Sessions that the client and this server have not both closed.
    public int OpenSessions => Volatile.Read(ref _openSessions);

    public void OnPacket(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload, "The client's message");
        byte number = reader.ReadByte();
        switch (number)
        {
            case SshMessage.GlobalRequest:
                OnGlobalRequest(ref reader);
                break;
            case SshMessage.ChannelOpen:
                OnOpen(ref reader);
                break;
            case >= SshMessage.ChannelWindowAdjust and <= SshMessage.ChannelRequest:
                OnChannelMessage(number, ref reader);
                break;
            case SshMessage.RequestSuccess
            or SshMessage.RequestFailure
            or SshMessage.ChannelOpenConfirmation
            or SshMessage.ChannelOpenFailure
            or SshMessage.ChannelSuccess
            or SshMessage.ChannelFailure:
                // This server asks nothing by itself. It is the answer to something that the test sent, who finds it in
                // ReceivedAsync.
                break;
            default:
                throw Violation($"message {number}, which the connection protocol does not have");
        }

        sender.Flush();
    }

    // The connection has ended: the programs read 0 and cannot write any more.
    public void End()
    {
        foreach (PeerChannel channel in _channels.Values)
        {
            channel.Lose();
        }

        _channels.Clear();
        Volatile.Write(ref _openSessions, 0);
    }

    private static RemoteProtocolException Violation(string fault) => new($"The client broke the protocol: it sent {fault}.");

    private void OnGlobalRequest(ref WireReader reader)
    {
        string name = reader.ReadText();
        if (reader.ReadBoolean())
        {
            sender.Enqueue([IsRefused(name) ? SshMessage.RequestFailure : SshMessage.RequestSuccess]);
        }
    }

    private void OnOpen(ref WireReader reader)
    {
        string type = reader.ReadText();
        uint clientNumber = reader.ReadUInt32();
        uint window = reader.ReadUInt32();
        uint maxPacket = reader.ReadUInt32();
        if (maxPacket == 0)
        {
            throw Violation("an open of a channel that takes packets of 0 bytes");
        }

        RemoteEndpoint? target = null;
        if (type == "session")
        {
            reader.ExpectEnd();
        }
        else if (type == "direct-tcpip")
        {
            target = ReadTarget(ref reader);
        }

        if (RefusalOf(type, target) is { } reason)
        {
            RefuseOpen(clientNumber, reason);
            return;
        }

        uint number = _nextNumber++;
        var channel = new PeerChannel(sender, type, target, clientNumber, window, maxPacket);
        _channels.Add(number, channel);

        // A flow that is sending takes an answer along at once, so whoever reads it finds the session counted.
        if (target is null)
        {
            Interlocked.Increment(ref _openSessions);
        }

        ConfirmOpen(clientNumber, number);
        if (target is not null)
        {
            Run(channel);
        }
    }

    // The reason to refuse an open, or null.
    private uint? RefusalOf(string type, RemoteEndpoint? target)
    {
        if (IsRefused(type))
        {
            return AdministrativelyProhibited;
        }

        return type switch
        {
            "session" when OpenSessions >= options.MaxSessions => ResourceShortage,
            "direct-tcpip" when target is null => ConnectFailed,
            "session" or "direct-tcpip" => null,
            _ => UnknownChannelType,
        };
    }

    // Null: no address that this server could connect to.
    private static RemoteEndpoint? ReadTarget(ref WireReader reader)
    {
        string host = reader.ReadText();
        uint port = reader.ReadUInt32();
        _ = reader.ReadString();
        _ = reader.ReadUInt32();
        reader.ExpectEnd();
        try
        {
            return new RemoteEndpoint(host, (int)Math.Min(port, int.MaxValue));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private void ConfirmOpen(uint clientNumber, uint number)
    {
        using var confirmation = new WireBuffer();
        confirmation.WriteByte(SshMessage.ChannelOpenConfirmation);
        confirmation.WriteUInt32(clientNumber);
        confirmation.WriteUInt32(number);
        confirmation.WriteUInt32(PeerChannel.Window);
        confirmation.WriteUInt32(PeerChannel.MaxPacket);
        sender.Enqueue(confirmation.Span);
    }

    private void RefuseOpen(uint clientNumber, uint reason)
    {
        using var failure = new WireBuffer();
        failure.WriteByte(SshMessage.ChannelOpenFailure);
        failure.WriteUInt32(clientNumber);
        failure.WriteUInt32(reason);
        failure.WriteText("the scripted server refuses this channel");
        failure.WriteText("");
        sender.Enqueue(failure.Span);
    }

    private void OnChannelMessage(byte number, ref WireReader reader)
    {
        uint own = reader.ReadUInt32();
        if (!_channels.TryGetValue(own, out PeerChannel? channel))
        {
            throw Violation($"message {number} for channel {own}, which is not open");
        }

        switch (number)
        {
            case SshMessage.ChannelWindowAdjust:
                uint count = reader.ReadUInt32();
                reader.ExpectEnd();
                channel.OnAdjust(count);
                break;
            case SshMessage.ChannelData:
                ReadOnlySpan<byte> data = reader.ReadString();
                reader.ExpectEnd();
                channel.OnData(data);
                break;
            case SshMessage.ChannelExtendedData:
                _ = reader.ReadUInt32();
                int length = reader.ReadString().Length;
                reader.ExpectEnd();
                channel.OnExtendedData(length);
                break;
            case SshMessage.ChannelEof:
                reader.ExpectEnd();
                channel.OnEof();
                break;
            case SshMessage.ChannelClose:
                reader.ExpectEnd();
                _channels.Remove(own);
                if (channel.Session.Target is null)
                {
                    Interlocked.Decrement(ref _openSessions);
                }

                channel.OnClose();
                break;
            case SshMessage.ChannelRequest:
                OnRequest(channel, ref reader);
                break;
        }
    }

    // The answer leaves in front of anything that the program it starts says.
    private void OnRequest(PeerChannel channel, ref WireReader reader)
    {
        string type = reader.ReadText();
        bool wantsReply = reader.ReadBoolean();
        bool startsProgram = false;
        bool isAccepted = channel.Session.Target is null && Apply(channel.Session, type, ref reader, out startsProgram);
        if (wantsReply)
        {
            channel.Answer(isAccepted);
        }

        if (startsProgram)
        {
            Run(channel);
        }
    }

    // RFC 4254 section 6, and the break of RFC 4335. A session has one program, and no request that this server does not know.
    private bool Apply(PeerSession session, string type, ref WireReader reader, out bool startsProgram)
    {
        startsProgram = false;
        if (IsRefused(type))
        {
            return false;
        }

        switch (type)
        {
            case "pty-req":
                string terminal = reader.ReadText();
                TerminalSize size = ReadSize(ref reader);
                _ = reader.ReadString();
                session.SetTerminal(terminal, size);
                break;
            case "window-change":
                session.Resize(ReadSize(ref reader));
                break;
            case "env":
                session.SetVariable(reader.ReadText(), reader.ReadText());
                break;
            case "signal":
                session.AddSignal(reader.ReadText());
                break;
            case "break":
                _ = reader.ReadUInt32();
                break;
            case "shell" or "exec" or "subsystem":
                string argument = type == "shell" ? "" : reader.ReadText();
                if (session.Start is not null)
                {
                    return false;
                }

                session.Begin(type, argument);
                startsProgram = true;
                break;
            default:
                return false;
        }

        reader.ExpectEnd();
        return true;
    }

    private static TerminalSize ReadSize(ref WireReader reader) =>
        new((int)reader.ReadUInt32(), (int)reader.ReadUInt32(), (int)reader.ReadUInt32(), (int)reader.ReadUInt32());

    private bool IsRefused(string name) => options.Refuses?.Invoke(name) ?? false;

    private void Run(PeerChannel channel) => _ = Task.Run(() => RunAsync(channel));

    private async Task RunAsync(PeerChannel channel)
    {
        try
        {
            Func<PeerSession, Task> program = options.Program ?? EchoAsync;
            await program(channel.Session).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException && channel.HasGone)
        {
            // The client was through with the channel before the program was.
        }
        catch (Exception e)
        {
            programFailed(e);
        }

        channel.Close();
    }

    private static async Task EchoAsync(PeerSession session)
    {
        byte[] buffer = new byte[PeerChannel.MaxPacket];
        int read;
        while ((read = await session.Input.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            await session.Output.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
        }

        await session.ExitAsync(0).ConfigureAwait(false);
    }
}
