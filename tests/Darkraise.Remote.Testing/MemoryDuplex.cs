using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// A connection in memory: two joined streams, what one writes the other reads. A read or a write allocates nothing once the
// buffers have grown to what they hold at most, whether it waits or not.
[Experimental("DRREMOTE001")]
internal sealed class MemoryDuplex
{
    // The capacity is that of each direction: so many bytes wait there to be read before a write waits. The delay passes on
    // the clock between a write and its arrival at the other end; what is under way counts against the capacity.
    public MemoryDuplex(int capacity = 262_144, TimeSpan delay = default, TimeProvider? time = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
        var toFirst = new MemoryDuplexPipe(capacity, delay, time ?? TimeProvider.System);
        var toSecond = new MemoryDuplexPipe(capacity, delay, time ?? TimeProvider.System);
        First = new MemoryDuplexStream(incoming: toFirst, outgoing: toSecond);
        Second = new MemoryDuplexStream(incoming: toSecond, outgoing: toFirst);
    }

    public MemoryDuplexStream First { get; }

    public MemoryDuplexStream Second { get; }
}
