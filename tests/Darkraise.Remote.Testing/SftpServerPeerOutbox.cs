using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;

namespace Darkraise.Remote.Testing;

// The answers of a session on their way to a stream: the sink takes them without a wait, and a loop writes them in their order.
[Experimental("DRREMOTE001")]
internal sealed class SftpServerPeerOutbox(Stream output) : IRemoteByteSink
{
    // With more than this waiting for the client nothing new is read from it, much as sftp-server has it.
    private const int MaxWaiting = 1_048_576;

    private readonly Channel<byte[]> _answers = Channel.CreateUnbounded<byte[]>(
        new UnboundedChannelOptions { SingleReader = true }
    );

    // Wakes the one that waits for room.
    private readonly AsyncSignal _changed = new();
    private long _waiting;
    private volatile bool _isOver;

    public void OnData(ReadOnlySpan<byte> data)
    {
        Interlocked.Add(ref _waiting, data.Length);
        _answers.Writer.TryWrite(data.ToArray());
    }

    public void OnEnd(RemoteException? cause) => _answers.Writer.TryComplete();

    // Done when the session has ended and all of it is written. A stream that fails ends it with its exception.
    public async Task WriteAllAsync()
    {
        try
        {
            await foreach (byte[] answer in _answers.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                await output.WriteAsync(answer).ConfigureAwait(false);
                Interlocked.Add(ref _waiting, -answer.Length);
                _changed.Set();
            }
        }
        finally
        {
            _isOver = true;
            _changed.Set();
        }
    }

    // One caller at a time.
    public async Task WaitForRoomAsync()
    {
        while (Interlocked.Read(ref _waiting) > MaxWaiting && !_isOver)
        {
            await _changed.WaitAsync().ConfigureAwait(false);
        }
    }
}
