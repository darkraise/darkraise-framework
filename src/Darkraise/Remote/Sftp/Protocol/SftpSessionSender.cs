using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Darkraise.Remote.Sftp.Protocol;

// Hands the messages of a session to its link, whole and in the order in which they were queued. Two writes are in the link at
// a time: the second waits there while the first leaves, so the channel goes from one to the next without waiting for a thread
// of this side. Small messages that wait together leave in one write.
//
// The lock is the session's. Attach, Enqueue and Stop are called under it. Flush is not, because a link may bring the answer on
// the same stack.
[Experimental("DRREMOTE001")]
internal sealed class SftpSessionSender
{
    // A message up to the first length shares its write with others like it, and that write stays within the second one, which
    // is a packet of the channel. To copy a longer message would cost more than a write of its own.
    private const int MaxSharedMessage = 4 * 1024;
    private const int MaxSharedWrite = 32 * 1024;

    private readonly Lock _gate;
    private readonly SftpSessionSettings _settings;
    private readonly Action<Exception> _onFailed;
    private readonly Slot _first;
    private readonly Slot _second;

    // What follows is guarded by the lock.
    private readonly Queue<Outgoing> _queue = new();
    private ISftpLink? _link;
    private bool _isStopped;

    // Somebody is handing writes over, and he takes along what is queued meanwhile. Two at once could change the order.
    private bool _isHandingOver;

    // `onFailed` hears of the first write that fails, without the lock. Nothing is sent from then on.
    public SftpSessionSender(Lock gate, SftpSessionSettings settings, Action<Exception> onFailed)
    {
        _gate = gate;
        _settings = settings;
        _onFailed = onFailed;
        _first = new Slot(this);
        _second = new Slot(this);
    }

    // The link comes later than the session it is opened for.
    public void Attach(ISftpLink link) => _link = link;

    // Flush follows. The message is the sender's from here on, and `bytes` are what Seal gave for it.
    public void Enqueue(SftpMessage message, ReadOnlyMemory<byte> bytes)
    {
        if (_isStopped)
        {
            message.Release();
            return;
        }

        _queue.Enqueue(new Outgoing(message, bytes));
    }

    // What was not handed over yet is never sent. A buffer that the link still reads goes back when its write has ended.
    public void Stop()
    {
        _isStopped = true;
        while (_queue.TryDequeue(out Outgoing next))
        {
            next.Message.Release();
        }
    }

    // Hands over what is queued for as long as there is a free slot for a write. It waits for nothing.
    public void Flush()
    {
        lock (_gate)
        {
            if (_isHandingOver || _queue.Count == 0)
            {
                return;
            }

            _isHandingOver = true;
        }

        while (Load() is { } slot)
        {
            HandOver(slot);
        }
    }

    // A slot with what the next write carries. Null when nothing is queued or no slot is free, and then handing over has ended.
    private Slot? Load()
    {
        lock (_gate)
        {
            Slot slot = _first.IsFree ? _first : _second;
            if (_link is null || !slot.IsFree || !_queue.TryDequeue(out Outgoing next))
            {
                _isHandingOver = false;
                return null;
            }

            slot.IsFree = false;
            slot.Add(next);
            while (
                next.Bytes.Length <= MaxSharedMessage
                && _queue.TryPeek(out next)
                && next.Bytes.Length <= MaxSharedMessage
                && slot.Length + next.Bytes.Length <= MaxSharedWrite
            )
            {
                slot.Add(_queue.Dequeue());
            }

            return slot;
        }
    }

    private void HandOver(Slot slot)
    {
        Exception? error = null;
        try
        {
            if (!slot.TryEnd(_link!.WriteAsync(slot.Pack(_settings))))
            {
                // OnWritten follows, on whatever thread, and may have loaded the slot again by now.
                return;
            }
        }
        catch (Exception e)
        {
            error = e;
        }

        Free(slot, error);
    }

    // The end of a write that was not over at once.
    private void OnWritten(Slot slot)
    {
        Exception? error = null;
        try
        {
            slot.End();
        }
        catch (Exception e)
        {
            error = e;
        }

        Free(slot, error);
        Flush();
    }

    private void Free(Slot slot, Exception? error)
    {
        slot.Release();
        bool isFirstFailure;
        lock (_gate)
        {
            slot.IsFree = true;
            isFirstFailure = error is not null && !_isStopped;
            if (isFirstFailure)
            {
                // A message may lack its end now, and the server would take what comes behind it for that end.
                Stop();
            }
        }

        if (isFirstFailure)
        {
            _onFailed(error!);
        }
    }

    private readonly record struct Outgoing(SftpMessage Message, ReadOnlyMemory<byte> Bytes);

    // One write: what it carries, and the wait for its end. A session uses the same two over and over, so that a write that has
    // to wait costs no object. A slot belongs to whoever has loaded it until its write has ended.
    private sealed class Slot
    {
        private readonly Action _onWritten;
        private readonly List<Outgoing> _messages = [];
        private byte[]? _shared;
        private ConfiguredValueTaskAwaitable.ConfiguredValueTaskAwaiter _write;

        public Slot(SftpSessionSender sender) => _onWritten = () => sender.OnWritten(this);

        // Guarded by the lock.
        public bool IsFree { get; set; } = true;

        public int Length { get; private set; }

        public void Add(Outgoing message)
        {
            _messages.Add(message);
            Length += message.Bytes.Length;
        }

        // The bytes of the write. Those of several messages come together in one buffer.
        public ReadOnlyMemory<byte> Pack(SftpSessionSettings settings)
        {
            foreach (Outgoing message in _messages)
            {
                SftpLog.Sent(settings, message.Bytes.Span);
            }

            if (_messages.Count == 1)
            {
                return _messages[0].Bytes;
            }

            _shared = RemoteBuffers.Rent(Length);
            int written = 0;
            foreach (Outgoing message in _messages)
            {
                message.Bytes.Span.CopyTo(_shared.AsSpan(written));
                written += message.Bytes.Length;
            }

            return _shared.AsMemory(0, written);
        }

        // True when the write is over already, and it throws when that one has failed. After false OnWritten follows.
        public bool TryEnd(ValueTask write)
        {
            ConfiguredValueTaskAwaitable.ConfiguredValueTaskAwaiter awaiter = write.ConfigureAwait(false).GetAwaiter();
            if (awaiter.IsCompleted)
            {
                awaiter.GetResult();
                return true;
            }

            _write = awaiter;
            awaiter.UnsafeOnCompleted(_onWritten);
            return false;
        }

        // Once for each write, as a ValueTask allows.
        public void End()
        {
            ConfiguredValueTaskAwaitable.ConfiguredValueTaskAwaiter awaiter = _write;
            _write = default;
            awaiter.GetResult();
        }

        // The link reads the buffers no longer.
        public void Release()
        {
            foreach (Outgoing message in _messages)
            {
                message.Message.Release();
            }

            _messages.Clear();
            Length = 0;
            if (_shared is not null)
            {
                RemoteBuffers.Return(_shared, clear: true);
                _shared = null;
            }
        }
    }
}
