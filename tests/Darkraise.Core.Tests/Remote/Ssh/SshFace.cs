using System.Buffers.Binary;
using System.Collections.Concurrent;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh;

// What the tests of the public face share: the options that lead to a scripted server, and stand-ins for what an application
// hands in.
internal static class SshFace
{
    public const string Host = "peer.test";

    // The scripted server's. A secret serves any number of connects, and no test disposes of these.
    public static RemoteSecret Password { get; } = RemoteSecret.FromText("password");

    public static RemoteSecret WrongPassword { get; } = RemoteSecret.FromText("wrong");

    public static SshConnectionOptions OptionsFor(ConnectionRoute route) =>
        new(Host, "user", new StubVerifier()) { Authentication = [new SshPasswordAuthentication(Password)], Route = route };

    public static Task<SshConnection> ConnectAsync(SshServerPeer peer) =>
        SshConnection.ConnectAsync(OptionsFor(peer.Route), TestContext.Current.CancellationToken);

    // The next channel that the client has opened: its type, the client's number for it, and what stands behind the largest
    // packet.
    public static async Task<(string Type, uint Id, byte[] Extra)> NextOpenAsync(this SshServerPeer peer)
    {
        byte[] payload = await peer.ReceivedAsync(SshMessage.ChannelOpen, TestContext.Current.CancellationToken);
        return Read(payload);

        static (string Type, uint Id, byte[] Extra) Read(byte[] payload)
        {
            var reader = new WireReader(payload, "the client's open");
            Assert.Equal(SshMessage.ChannelOpen, reader.ReadByte());
            string type = reader.ReadText();
            uint id = reader.ReadUInt32();
            _ = reader.ReadUInt64();
            return (type, id, reader.ReadBytes(reader.Remaining).ToArray());
        }
    }

    // The next request that the client has made on a channel: its type, whether it wants an answer, and what stands behind that.
    public static async Task<(string Type, bool WantsReply, byte[] Body)> NextRequestAsync(this SshServerPeer peer)
    {
        byte[] payload = await peer.ReceivedAsync(SshMessage.ChannelRequest, TestContext.Current.CancellationToken);
        return Read(payload);

        static (string Type, bool WantsReply, byte[] Body) Read(byte[] payload)
        {
            var reader = new WireReader(payload, "the client's request");
            Assert.Equal(SshMessage.ChannelRequest, reader.ReadByte());
            _ = reader.ReadUInt32();
            string type = reader.ReadText();
            bool wantsReply = reader.ReadBoolean();
            return (type, wantsReply, reader.ReadBytes(reader.Remaining).ToArray());
        }
    }

    // A message of the server that is a number and one of the client's channels: an answer to a request, an EOF, a CLOSE.
    public static Task SayAsync(this SshServerPeer peer, byte number, uint channel)
    {
        byte[] payload = new byte[5];
        payload[0] = number;
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(1), channel);
        return peer.SendAsync(payload).WaitAsync(TestContext.Current.CancellationToken);
    }

    // Returns when the client has taken everything that was sent to it before, and all that it had to say by then has arrived. It
    // asks twice, because the answer to a ping goes ahead of what waits on the client's channels.
    public static async Task CatchUpAsync(this SshServerPeer peer)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        for (int i = 0; i < 2; i++)
        {
            await peer.SendAsync(new byte[] { SshMessage.Ping, 0, 0, 0, 0 }).WaitAsync(token);
            await peer.ReceivedAsync(SshMessage.Pong, token);
        }
    }

    // Moves the clock until the task has ended, a step at a time, because what waits for the clock may begin to only after a
    // step.
    public static async Task AdvanceUntilAsync(this ManualClock clock, Task ended, TimeSpan step)
    {
        while (!ended.IsCompleted)
        {
            clock.Advance(step);
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }
}

// Accepts every key, or does what the test says, and keeps what it was asked.
internal sealed class StubVerifier(Func<HostKeyContext, CancellationToken, ValueTask<HostKeyDecision>>? answer = null)
    : IHostKeyVerifier
{
    private readonly ConcurrentQueue<HostKeyContext> _asked = new();

    public IEnumerable<HostKeyContext> Asked => _asked;

    public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken)
    {
        _asked.Enqueue(context);
        return answer is null ? ValueTask.FromResult(HostKeyDecision.Accept) : answer(context, cancellationToken);
    }

    public ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(RemoteEndpoint endpoint, CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<string>>([]);
}

// Keeps back what the server answers to the client's opens, or to its requests, as long as the test wants.
internal sealed class HeldAnswers
{
    private volatile bool _holdsOpens;
    private volatile bool _holdsRequests;

    public bool HoldOpens
    {
        get => _holdsOpens;
        set => _holdsOpens = value;
    }

    public bool HoldRequests
    {
        get => _holdsRequests;
        set => _holdsRequests = value;
    }

    public IReadOnlyList<ReadOnlyMemory<byte>> Pass(ReadOnlyMemory<byte> payload)
    {
        bool isHeld = payload.Span[0] switch
        {
            SshMessage.ChannelOpenConfirmation or SshMessage.ChannelOpenFailure => _holdsOpens,
            SshMessage.ChannelSuccess or SshMessage.ChannelFailure => _holdsRequests,
            _ => false,
        };
        return isHeld ? [] : [payload];
    }
}

// Does with each phase what the test says.
internal sealed class StubProgress(Action<RemoteProgress> report) : IProgress<RemoteProgress>
{
    public void Report(RemoteProgress value) => report(value);
}

// Passes everything on to another stream and tells when it was disposed.
internal sealed class WatchedStream(Stream inner) : Stream
{
    private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Disposed => _disposed.Task;

    public override bool CanRead => inner.CanRead;

    public override bool CanSeek => false;

    public override bool CanWrite => inner.CanWrite;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        inner.ReadAsync(buffer, cancellationToken);

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        inner.WriteAsync(buffer, cancellationToken);

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
            _disposed.TrySetResult();
        }

        base.Dispose(disposing);
    }
}
