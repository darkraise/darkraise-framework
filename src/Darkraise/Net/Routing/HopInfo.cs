using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;

namespace Darkraise.Net.Routing;

/// <summary>
/// Information about a single hop in a route trace.
/// </summary>
public sealed class HopInfo
{
    private int _packetsSent;
    private int _packetsReceived;
    private long _lastRtt;
    private long _bestRtt = long.MaxValue;
    private long _worstRtt = long.MinValue;
    private double _sumRtt;
    private double _sumSqRtt;
    private readonly object _rttLock = new();

    /// <summary>
    /// Gets the TTL (hop number) for this hop.
    /// </summary>
    public required int Ttl { get; init; }

    /// <summary>
    /// Gets or sets the IP address of the hop.
    /// </summary>
    public IPAddress? Address { get; set; }

    /// <summary>
    /// Gets or sets the resolved hostname of the hop.
    /// </summary>
    public string? HostName { get; set; }

    /// <summary>
    /// Gets the collection of individual probe statistics (when LogPingHistory is enabled).
    /// Thread-safe for concurrent additions from multiple probes.
    /// </summary>
    public ConcurrentBag<HopStats> Stats { get; } = [];

    /// <summary>
    /// Gets or sets when the last probe was sent.
    /// </summary>
    public DateTime LastSentAt { get; set; }

    /// <summary>
    /// Gets or sets when the last reply was received.
    /// </summary>
    public DateTime LastReceivedAt { get; set; }

    /// <summary>
    /// Gets or sets when this hop info was last updated, which every probe does, a lost one too.
    /// </summary>
    public DateTime LastUpdatedAt { get; set; }

    /// <summary>
    /// Gets or sets whether this hop is the final destination.
    /// </summary>
    public bool IsDestination { get; set; }

    /// <summary>
    /// Gets or sets whether this hop is reachable.
    /// </summary>
    public bool IsReachable { get; set; }

    /// <summary>
    /// Gets the status of the last probe: <see cref="IPStatus.Unknown"/> before the first one, and after one that the system
    /// could not send.
    /// </summary>
    public IPStatus LastStatus { get; internal set; } = IPStatus.Unknown;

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
    /// Gets the best (minimum) round-trip time in milliseconds, or <see cref="long.MaxValue"/> before the first reply.
    /// </summary>
    public long BestRtt => Interlocked.Read(ref _bestRtt);

    /// <summary>
    /// Gets the worst (maximum) round-trip time in milliseconds, or <see cref="long.MinValue"/> before the first reply.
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
    /// Gets the sum of squared round-trip times (for standard deviation).
    /// </summary>
    public double SumSqRtt
    {
        get
        {
            lock (_rttLock)
                return _sumSqRtt;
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
    /// Gets the standard deviation of round-trip times.
    /// </summary>
    public double StdDev => PacketsReceived < 2 ? 0 : Math.Sqrt(Math.Max(0, (SumSqRtt / PacketsReceived) - Math.Pow(AvgRtt, 2)));

    /// <summary>
    /// Increments the packets sent counter.
    /// </summary>
    internal void IncrementSent() => Interlocked.Increment(ref _packetsSent);

    /// <summary>
    /// Increments the packets received counter.
    /// </summary>
    internal void IncrementReceived() => Interlocked.Increment(ref _packetsReceived);

    /// <summary>
    /// Updates RTT statistics with a new measurement.
    /// </summary>
    /// <param name="rtt">The round-trip time in milliseconds.</param>
    public void UpdateRtt(long rtt)
    {
        Interlocked.Exchange(ref _lastRtt, rtt);
        if (rtt >= 0)
        {
            InterlockedMin(ref _bestRtt, rtt);
            InterlockedMax(ref _worstRtt, rtt);
            lock (_rttLock)
            {
                _sumRtt += rtt;
                _sumSqRtt += rtt * rtt;
            }
        }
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

    /// <summary>
    /// Gets a display name for this hop.
    /// </summary>
    public string GetDisplayName()
    {
        if (!string.IsNullOrEmpty(HostName))
            return HostName;
        if (Address is not null)
            return Address.ToString();
        if (LastStatus == IPStatus.TimedOut)
            return "Request timed out";
        return "No response";
    }
}
