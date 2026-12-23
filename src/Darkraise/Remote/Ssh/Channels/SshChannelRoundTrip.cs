using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

// The smallest round trip of a connection. Each open and each request that was answered measures one. A server takes its time
// over some answers, so only the smallest says something about the way there and back. Used from any thread, without a lock.
[Experimental("DRREMOTE001")]
internal sealed class SshChannelRoundTrip(TimeProvider time)
{
    private const long Unknown = long.MaxValue;

    // In the clock's own unit.
    private long _smallest = Unknown;

    public long Now => time.GetTimestamp();

    // The answer to what was sent at that time has come.
    public void Measure(long sentAt)
    {
        long elapsed = Now - sentAt;
        long smallest = Volatile.Read(ref _smallest);
        while (elapsed < smallest)
        {
            long found = Interlocked.CompareExchange(ref _smallest, elapsed, smallest);
            if (found == smallest)
            {
                return;
            }

            smallest = found;
        }
    }

    // Whether no more than two round trips lie between the two times.
    public bool IsWithinTwo(long from, long to)
    {
        long smallest = Volatile.Read(ref _smallest);
        return smallest != Unknown && to - from <= 2 * smallest;
    }
}
