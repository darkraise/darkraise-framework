using System.Net;

namespace Darkraise.Net.Watching;

/// <summary>
/// Accumulated results from ping watching.
/// </summary>
public sealed class PingWatchResult
{
    private int _packetsSent;
    private int _packetsReceived;
    private long _lastRtt;
    private long _bestRtt = long.MaxValue;
    private long _worstRtt = long.MinValue;
    private double _sumRtt;
    private readonly object _rttLock = new();

    /// <summary>
    /// Gets or sets the hostname being pinged.
    /// </summary>
    public string? Hostname { get; set; }

    /// <summary>
    /// Gets or sets the destination IP address.
    /// </summary>
    public IPAddress? Destination { get; set; }

    /// <summary>
    /// Gets the number of packets sent.
    /// </summary>
    public int PacketsSent => Volatile.Read(ref _packetsSent);

    /// <summary>
    /// Gets the number of packets received.
    /// </summary>
    public int PacketsReceived => Volatile.Read(ref _packetsReceived);

    /// <summary>
    /// Gets the last round-trip time in milliseconds.
    /// </summary>
    public long LastRtt => Interlocked.Read(ref _lastRtt);

    /// <summary>
    /// Gets the best (minimum) round-trip time in milliseconds.
    /// </summary>
    public long BestRtt => Interlocked.Read(ref _bestRtt);

    /// <summary>
    /// Gets the worst (maximum) round-trip time in milliseconds.
    /// </summary>
    public long WorstRtt => Interlocked.Read(ref _worstRtt);

    /// <summary>
    /// Gets the sum of all round-trip times.
    /// </summary>
    public double SumRtt
    {
        get
        {
            lock (_rttLock)
                return _sumRtt;
        }
    }

    /// <summary>
    /// Gets the packet loss percentage.
    /// </summary>
    public double LossPercent => PacketsReceived == 0 ? 100 : (PacketsSent - PacketsReceived) * 100.0 / PacketsSent;

    /// <summary>
    /// Gets the average round-trip time in milliseconds.
    /// </summary>
    public double AvgRtt => PacketsReceived > 0 ? SumRtt / PacketsReceived : 0;

    /// <summary>
    /// Gets or sets the timestamp of the last update.
    /// </summary>
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Gets whether any packets have been received.
    /// </summary>
    public bool IsReachable => PacketsReceived > 0;

    /// <summary>
    /// Updates RTT statistics with a successful ping.
    /// </summary>
    internal void RecordSuccess(IPAddress address, long rtt)
    {
        Destination = address;
        Interlocked.Increment(ref _packetsSent);
        Interlocked.Increment(ref _packetsReceived);
        Interlocked.Exchange(ref _lastRtt, rtt);

        lock (_rttLock)
        {
            _sumRtt += rtt;
        }

        InterlockedMin(ref _bestRtt, rtt);
        InterlockedMax(ref _worstRtt, rtt);

        Timestamp = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Records a failed ping.
    /// </summary>
    internal void RecordFailure()
    {
        Interlocked.Increment(ref _packetsSent);
        Interlocked.Exchange(ref _lastRtt, 0);
        Timestamp = DateTimeOffset.UtcNow;
    }

    private static void InterlockedMin(ref long location, long value)
    {
        long current;
        do
        {
            current = Interlocked.Read(ref location);
        } while (value < current && Interlocked.CompareExchange(ref location, value, current) != current);
    }

    private static void InterlockedMax(ref long location, long value)
    {
        long current;
        do
        {
            current = Interlocked.Read(ref location);
        } while (value > current && Interlocked.CompareExchange(ref location, value, current) != current);
    }
}
