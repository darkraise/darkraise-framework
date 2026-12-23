using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

// What the peer may send on one channel. Bytes are consumed when somebody has taken them, or when nobody ever will. A quarter
// of the window consumed is given back in one adjustment, so that the peer never has to wait while the reader keeps up: with a
// half, no more than half of the window could be on its way. Guarded by the channel's lock.
//
// One window in one round trip is all that a channel can carry. When half of it is consumed within two of the smallest round
// trips, the window is what holds the channel back, and it doubles: as far as MaxChannelWindow and the budget let it, and only
// for a reader that keeps up. One that lags has a full buffer to read from, which a larger window would only make longer.
[Experimental("DRREMOTE001")]
internal sealed class SshChannelReceiveWindow(SshChannelBudget budget, SshChannelRoundTrip roundTrip, int size, int largest)
{
    // What the peer may still send, by what it has been told.
    private long _granted = size;

    // Consumed, and not in an adjustment yet.
    private long _consumed;

    // The adjustment that waits to be written. There is one at a time: what comes to it before it leaves makes it larger.
    private long _adjustment;

    // The measurement under way: what readers have got since it began, and whether one of them had to wait for it.
    private long _delivered;
    private long _measuredFrom;
    private bool _keepsUp;

    private bool _isStopped;

    // The whole window: what is granted, what is buffered and what is about to be given back add up to it.
    public int Size { get; private set; } = size;

    // The peer has to wait, and nothing is on its way to it. Nobody waits once nothing is given back any more.
    public bool IsUsedUp => _granted == 0 && !HasAdjustment && !_isStopped;

    public bool HasAdjustment => _adjustment > 0;

    // The channel is open, and data can come from here on.
    public void Start() => _measuredFrom = roundTrip.Now;

    // Counts what has arrived. False when the peer had no right to send so much.
    public bool TryReceive(int length)
    {
        if (length > _granted)
        {
            return false;
        }

        _granted -= length;
        return true;
    }

    // Somebody has got these bytes. `waited` says that they were wanted before they came, by a read that waited or by a sink.
    public void Consume(int length, bool waited)
    {
        if (_isStopped)
        {
            return;
        }

        _delivered += length;
        _keepsUp |= waited;
        if (2 * _delivered >= Size)
        {
            long now = roundTrip.Now;
            if (_keepsUp && roundTrip.IsWithinTwo(_measuredFrom, now))
            {
                Grow();
            }

            _delivered = 0;
            _measuredFrom = now;
            _keepsUp = false;
        }

        GiveBack(length);
    }

    // Nobody will ever get these bytes.
    public void Discard(long length)
    {
        if (!_isStopped)
        {
            GiveBack(length);
        }
    }

    // The peer has ended its side, or this side has closed the channel: nothing is given back any more.
    public void Stop()
    {
        _isStopped = true;
        _adjustment = 0;
    }

    // The adjustment, which is about to be written. What it grants counts from here on.
    public uint TakeAdjustment()
    {
        long adjustment = _adjustment;
        _adjustment = 0;
        _granted += adjustment;
        return (uint)adjustment;
    }

    private void Grow()
    {
        int larger = (int)Math.Min(2L * Size, largest);
        if (larger > Size && budget.TryGrow(Size, larger))
        {
            _adjustment += larger - Size;
            Size = larger;
        }
    }

    // An adjustment that waits already takes along whatever there is.
    private void GiveBack(long length)
    {
        _consumed += length;
        if (HasAdjustment || 4 * _consumed >= Size)
        {
            _adjustment += _consumed;
            _consumed = 0;
        }
    }
}
