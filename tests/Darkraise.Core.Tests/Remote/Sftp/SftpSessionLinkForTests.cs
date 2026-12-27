using System.Buffers.Binary;
using System.Text;
using System.Threading.Channels;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Tests.Remote.Sftp;

// The far side of a session, played by the test: it keeps what the session writes, and says what it is told to. Nothing here
// has a thread of its own, so what a test does has happened when the call returns.
//
// A write is over when WriteAsync returns. With HoldsWrites the test ends each of them, and the session goes on inside EndWrite.
internal sealed class SftpSessionLinkForTests : ISftpLink
{
    public static readonly RemoteEndpoint Endpoint = new("example.org", 22);

    // The most time a test may take, in milliseconds. What goes wrong with a session is most often a wait that never ends.
    public const int Limit = 30_000;

    // Without limits@openssh.com, so an opening asks for nothing more.
    public static readonly SftpHello Plain = new(SftpExtensions.None, 32_768, 32_768, 34_000);

    private readonly Lock _gate = new();
    private readonly List<byte[]> _writes = [];
    private readonly List<SentMessage> _messages = [];
    private readonly Queue<HeldWrite> _held = new();
    private readonly Channel<SentMessage> _unread = Channel.CreateUnbounded<SentMessage>();
    private readonly TaskCompletionSource<TerminalExit> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private SftpSession? _session;
    private int _calls;
    private int _disposals;

    public ManualClock Clock { get; } = new();

    public SftpSession Session => _session ?? throw new InvalidOperationException("No session was opened over the link.");

    public bool HoldsWrites { get; set; }

    // Gives the answer to a message inside the WriteAsync that brings it. Null: none.
    public Func<SentMessage, byte[]?>? Answers { get; set; }

    // Runs inside each WriteAsync, and what it throws is what that throws.
    public Action? Writing { get; set; }

    // The same for DisposeAsync.
    public Action? Closing { get; set; }

    public Task<TerminalExit> Completion => _exit.Task;

    public int Disposals => Volatile.Read(ref _disposals);

    // What each WriteAsync brought.
    public IReadOnlyList<byte[]> Writes
    {
        get
        {
            lock (_gate)
            {
                return [.. _writes];
            }
        }
    }

    // The messages in them.
    public IReadOnlyList<SentMessage> Messages
    {
        get
        {
            lock (_gate)
            {
                return [.. _messages];
            }
        }
    }

    public SftpMessageType[] MessageTypes => [.. Messages.Select(message => message.Type)];

    // The writes that EndWrite has not ended yet.
    public int HeldWrites
    {
        get
        {
            lock (_gate)
            {
                return _held.Count;
            }
        }
    }

    // A session past its opening. Without `limits` the default ones.
    public static SftpSessionLinkForTests Open(RemoteLimits? limits = null, SftpHello? hello = null, ISimpleLogger? logger = null)
    {
        var link = new SftpSessionLinkForTests();
        link._session = new SftpSession(link, link.SettingsWith(limits, logger), hello ?? Plain);
        return link;
    }

    // A string of the protocol: its length and its bytes.
    public static byte[] Text(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        return [0, 0, (byte)(bytes.Length >> 8), (byte)bytes.Length, .. bytes];
    }

    // The answer that a call has got. It is there by now, for nothing goes on behind the test's back.
    public static async Task ExpectAsync(SftpCall call, SftpMessageType type, byte[] body)
    {
        Assert.True(call.Answer.IsCompleted, "The call has no answer yet.");
        using SftpReply reply = await call.Answer;
        Assert.Equal(type, reply.Type);
        Assert.Equal(body, reply.Body.ToArray());
    }

    // What a task has failed with, which is over by now as well. Null: it has not failed.
    public static async Task<Exception?> FailureOfAsync(Task task)
    {
        Assert.True(task.IsCompleted, "The task is not over yet.");
        return await Record.ExceptionAsync(() => task);
    }

    // The lengths of the buffers that the action asks for, which it does on this thread.
    public static long[] RentedBy(Action action)
    {
        List<long> lengths = [];
        RemoteBuffers.RequestedForTests = lengths.Add;
        try
        {
            action();
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }

        return [.. lengths];
    }

    // Closes the session, which waits for nobody.
    public Task CloseAsync() => Session.DisposeAsync().AsTask().WaitAsync(TestContext.Current.CancellationToken);

    public SftpSessionSettings SettingsWith(RemoteLimits? limits = null, ISimpleLogger? logger = null) =>
        new(Endpoint, "SSH-2.0-OpenSSH_10.6", limits ?? RemoteLimits.Default, logger, Clock);

    // Opens a session over this link. `beforeLink` runs before the session is handed the link.
    public Task<SftpSession> OpenAsync(
        CancellationToken cancellationToken,
        Action<IRemoteByteSink>? beforeLink = null,
        ISimpleLogger? logger = null
    ) =>
        SftpSession.OpenAsync(
            (sink, _) =>
            {
                _session = (SftpSession)sink;
                beforeLink?.Invoke(sink);
                return Task.FromResult<ISftpLink>(this);
            },
            SettingsWith(logger: logger),
            cancellationToken
        );

    // Starts a request without a body, for the session does not look into one, and takes a place for it.
    public SftpCall Start(
        SftpMessageType request,
        SftpMessageType answer,
        int maxData = 0,
        SftpWindow? window = null,
        int share = 0
    )
    {
        Assert.True(Session.TryTakePlace());
        return Session.Start(new SftpMessage(request), answer, maxData, window, share);
    }

    public SftpCall Read(int maxData = 100) => Start(SftpMessageType.Read, SftpMessageType.Data, maxData);

    // The next message that the session has sent and nobody has read here, when it comes.
    public async Task<SentMessage> ReadAsync() => await _unread.Reader.ReadAsync(TestContext.Current.CancellationToken);

    // Says each of them in a call of its own.
    public void Say(params byte[][] answers)
    {
        foreach (byte[] answer in answers)
        {
            Session.OnData(answer);
        }
    }

    // Says all of it in pieces of one length.
    public void SayInPieces(byte[] answers, int length)
    {
        for (int i = 0; i < answers.Length; i += length)
        {
            Session.OnData(answers.AsSpan(i, Math.Min(length, answers.Length - i)));
        }
    }

    // How the server's program ended. The channel tells this behind the end of its data.
    public void Exit(TerminalExit exit) => _exit.TrySetResult(exit);

    // The connection has ended before the program did.
    public void Lose(RemoteException cause)
    {
        _exit.TrySetException(cause);

        // Nobody may be waiting for it.
        _ = _exit.Task.Exception;
    }

    // Ends the write that waits longest. Until then its bytes were the link's to read, so they are still what they were.
    public void EndWrite(Exception? error = null)
    {
        HeldWrite write;
        lock (_gate)
        {
            write = _held.Dequeue();
        }

        Assert.Equal(write.Copy, write.Memory.ToArray());
        if (error is null)
        {
            write.Done.SetResult();
        }
        else
        {
            write.Done.SetException(error);
        }
    }

    // Whether another thread gets at the session while this one waits for it, here for ten seconds at the most. A wait without a
    // limit could run the task on this thread, which the lock lets in again.
    public bool LetsOthersIn() =>
        Task.Run(Session.TryTakePlace, CancellationToken.None).Wait(TimeSpan.FromSeconds(10), CancellationToken.None);

    public ValueTask WriteAsync(ReadOnlyMemory<byte> data)
    {
        // Two at once would leave open which of them is the first.
        Assert.Equal(1, Interlocked.Increment(ref _calls));
        try
        {
            Writing?.Invoke();
            byte[] copy = data.ToArray();
            SentMessage[] messages = [.. Split(copy)];
            TaskCompletionSource? done = null;
            lock (_gate)
            {
                _writes.Add(copy);
                _messages.AddRange(messages);
                if (HoldsWrites)
                {
                    // Not RunContinuationsAsynchronously: EndWrite runs what follows.
                    done = new TaskCompletionSource();
                    _held.Enqueue(new HeldWrite(data, copy, done));
                }
            }

            foreach (SentMessage message in messages)
            {
                Assert.True(_unread.Writer.TryWrite(message));
                if (Answers?.Invoke(message) is { } answer)
                {
                    Session.OnData(answer);
                }
            }

            return done is null ? ValueTask.CompletedTask : new ValueTask(done.Task);
        }
        finally
        {
            Interlocked.Decrement(ref _calls);
        }
    }

    public ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref _disposals);
        Closing?.Invoke();
        return ValueTask.CompletedTask;
    }

    // A write holds whole messages. OpenSSH's server would put halves together as well, but no other write may come between them.
    private static IEnumerable<SentMessage> Split(byte[] data)
    {
        int position = 0;
        while (position < data.Length)
        {
            int length = sizeof(uint) + (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(position));
            byte[] message = data[position..(position + length)];
            uint id = BinaryPrimitives.ReadUInt32BigEndian(message.AsSpan(5));
            yield return new SentMessage((SftpMessageType)message[4], id, message[9..], message);
            position += length;
        }
    }

    // Body: what stands behind the id. Bytes: all of it.
    public sealed record SentMessage(SftpMessageType Type, uint Id, byte[] Body, byte[] Bytes);

    private sealed record HeldWrite(ReadOnlyMemory<byte> Memory, byte[] Copy, TaskCompletionSource Done);
}
