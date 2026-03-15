using System.Net.NetworkInformation;

namespace Darkraise.Net.Routing;

/// <summary>
/// Statistics for a single ping probe to a hop.
/// </summary>
public sealed class HopStats
{
    /// <summary>
    /// Gets or sets when the probe was sent.
    /// </summary>
    public DateTime SentAt { get; init; }

    /// <summary>
    /// Gets or sets when the reply was received.
    /// </summary>
    public DateTime ReceivedAt { get; init; }

    /// <summary>
    /// Gets or sets the ICMP status of the reply.
    /// </summary>
    public IPStatus Status { get; init; }

    /// <summary>
    /// Gets or sets the round-trip time in milliseconds.
    /// </summary>
    public long RoundtripTime { get; init; }
}
