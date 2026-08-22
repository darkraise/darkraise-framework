namespace Darkraise.Net;

/// <summary>
/// Interface for pinging hosts to check availability and response time.
/// </summary>
public interface IPinger
{
    /// <summary>
    /// Pings the specified host synchronously.
    /// </summary>
    /// <param name="host">The host to ping.</param>
    /// <param name="attempts">The number of ping attempts.</param>
    /// <param name="timeout">The timeout in milliseconds.</param>
    /// <returns>The average round-trip time in milliseconds, or PingFailedValue if failed.</returns>
    int Ping(string host, int attempts = 3, int timeout = NetConstants.PingDefaultTimeout);

    /// <summary>
    /// Pings the specified host asynchronously.
    /// </summary>
    /// <param name="host">The host to ping.</param>
    /// <param name="attempts">The number of ping attempts.</param>
    /// <param name="timeout">The timeout in milliseconds.</param>
    /// <param name="cancellationToken">Cancellation token checked between attempts.</param>
    /// <returns>The average round-trip time in milliseconds, or PingFailedValue if failed.</returns>
    Task<int> PingAsync(
        string host,
        int attempts = 3,
        int timeout = NetConstants.PingDefaultTimeout,
        CancellationToken cancellationToken = default
    );
}
