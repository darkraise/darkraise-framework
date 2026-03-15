namespace Darkraise.Net.Watching;

/// <summary>
/// Configuration options for the ping watcher.
/// </summary>
public sealed class PingWatcherOptions
{
    /// <summary>
    /// Gets or sets the interval between pings in milliseconds. Default is 1000.
    /// </summary>
    public int IntervalMs { get; init; } = 1000;

    /// <summary>
    /// Gets or sets the timeout for each ping in milliseconds. Default is 5000.
    /// </summary>
    public int TimeoutMs { get; init; } = 5000;

    /// <summary>
    /// Gets or sets whether to continuously ping or stop after one ping. Default is true.
    /// </summary>
    public bool ContinuousMode { get; init; } = true;

    /// <summary>
    /// Gets or sets the ping packet buffer size. Default is 64.
    /// </summary>
    public int BufferSize { get; init; } = 64;

    /// <summary>
    /// Gets or sets the polling interval for result updates in milliseconds. Default is 1000.
    /// </summary>
    public int PollingIntervalMs { get; init; } = 1000;
}
