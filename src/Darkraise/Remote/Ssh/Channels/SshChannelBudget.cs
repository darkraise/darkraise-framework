using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

// How many channels a connection holds and what their windows add up to, which is the most it can have to buffer. A window that
// was granted cannot be taken back, so two rules keep room for the channels that are still to come. MaxTotalWindow always has
// one MaxChannelPacketLength left for each channel that MaxChannels still allows: hence a channel opens with no less than that,
// however far the others have grown, and only their number refuses one. And what windows hold above InitialChannelWindow is at
// most half of MaxTotalWindow.
//
// The numbers change by compare-exchange and not under a lock, because a window grows while its channel's lock is held. That
// the limits fit together (MaxTotalWindow is at least MaxChannels times MaxChannelPacketLength) is checked before a connect.
[Experimental("DRREMOTE001")]
internal sealed class SshChannelBudget
{
    private readonly int _packet;
    private readonly int _initialWindow;
    private readonly int _maxChannels;
    private readonly long _total;

    // The windows of all channels, and one packet for each channel that may still be opened.
    private long _reserved;

    // What windows hold above the initial one.
    private long _grown;

    private long _count;

    // Completed when the next channel leaves. Null as long as nobody waits for that.
    private TaskCompletionSource? _left;

    public SshChannelBudget(RemoteLimits limits)
    {
        _packet = limits.MaxChannelPacketLength;
        _initialWindow = limits.InitialChannelWindow;
        _maxChannels = limits.MaxChannels;
        _total = limits.MaxTotalWindow;
        _reserved = (long)_maxChannels * _packet;
    }

    // The channels that count: those that are open or being opened, whichever side asked, and those that are closed while
    // something they have received is still unread.
    public int Count => (int)Volatile.Read(ref _count);

    // Counts one more channel and says how large its window is. False when there are MaxChannels already.
    public bool TryOpen(out int window)
    {
        window = 0;
        if (!TryAdd(ref _count, 1, _maxChannels))
        {
            return false;
        }

        long reserved = Volatile.Read(ref _reserved);
        while (true)
        {
            window = (int)Math.Min(_initialWindow, _total - reserved + _packet);
            long found = Interlocked.CompareExchange(ref _reserved, reserved + window - _packet, reserved);
            if (found == reserved)
            {
                return true;
            }

            reserved = found;
        }
    }

    // The next channel that leaves. Whoever found no room asks for it, looks once more, and waits then: one that has left
    // meanwhile would not be heard of.
    public Task NextToLeaveAsync()
    {
        TaskCompletionSource? left = Volatile.Read(ref _left);
        if (left is null)
        {
            var added = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            left = Interlocked.CompareExchange(ref _left, added, null) ?? added;
        }

        return left.Task;
    }

    // Grants a larger window, or nothing.
    public bool TryGrow(int window, int larger)
    {
        long above = Above(larger) - Above(window);
        if (!TryAdd(ref _grown, above, _total / 2))
        {
            return false;
        }

        if (TryAdd(ref _reserved, larger - window, _total))
        {
            return true;
        }

        Interlocked.Add(ref _grown, -above);
        return false;
    }

    // Gives back what a channel with this window held. A channel calls it under its lock: those who wait go on elsewhere.
    public void Leave(int window)
    {
        Interlocked.Add(ref _grown, -Above(window));
        Interlocked.Add(ref _reserved, _packet - window);
        Interlocked.Decrement(ref _count);
        EndWaits();
    }

    // Those who wait for a channel to leave look again.
    public void EndWaits() => Interlocked.Exchange(ref _left, null)?.SetResult();

    private long Above(int window) => Math.Max(0, window - _initialWindow);

    private static bool TryAdd(ref long value, long amount, long most)
    {
        long current = Volatile.Read(ref value);
        while (current + amount <= most)
        {
            long found = Interlocked.CompareExchange(ref value, current + amount, current);
            if (found == current)
            {
                return true;
            }

            current = found;
        }

        return false;
    }
}
