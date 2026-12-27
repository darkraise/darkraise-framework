namespace Darkraise.Net.Routing;

/// <summary>
/// Configuration options for route tracing.
/// </summary>
public sealed class RouteTracingOptions
{
    /// <summary>
    /// Gets or sets the destination host or IP address.
    /// </summary>
    public required string Destination { get; init; }

    /// <summary>
    /// Gets or sets the maximum number of hops to trace. Default is 30.
    /// </summary>
    public int MaxHops { get; init; } = 30;

    /// <summary>
    /// Gets or sets the timeout in milliseconds for each probe. Default is 5000.
    /// </summary>
    public int TimeoutMs { get; init; } = 5000;

    /// <summary>
    /// Gets or sets the interval between probes in milliseconds. Default is 1000.
    /// </summary>
    public int ProbeIntervalMs { get; init; } = 1000;

    /// <summary>
    /// Gets or sets the buffer size for ping packets. Default is 32.
    /// </summary>
    public int BufferSize { get; init; } = 32;

    /// <summary>
    /// Gets or sets custom buffer data. If null, uses repeated 'a' characters.
    /// </summary>
    public string? BufferData { get; init; }

    /// <summary>
    /// Gets or sets whether to continue probing after reaching the destination. Default is true. When it is false, the trace
    /// ends by itself once the destination has answered, each hop has had one probe answered or lost, and the names of the
    /// hops have been looked up. A destination that never answers is probed until <see cref="RouteTracer.StopAsync"/>.
    /// </summary>
    public bool ContinuousMode { get; init; } = true;

    /// <summary>
    /// Gets or sets whether to log individual ping history for each hop. Default is false.
    /// </summary>
    public bool LogPingHistory { get; init; }

    /// <summary>
    /// Gets or sets the polling interval for result updates in milliseconds. Default is 1000.
    /// </summary>
    public int PollingIntervalMs { get; init; } = 1000;
}
