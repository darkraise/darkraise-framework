using System.Net.NetworkInformation;
using Darkraise.Net.Watching;

namespace Darkraise.Net;

/// <summary>
/// Default implementation of IPinger using ICMP ping. Calls wait for one another, and one that waits when the pinger is
/// disposed ends with an <see cref="ObjectDisposedException"/>, and so does one whose ping the disposal breaks off.
/// </summary>
public sealed class Pinger : IPinger, IDisposable
{
    private readonly Ping? _ping;
    private readonly Func<string, int, PingProbe> _send;
    private readonly Func<string, int, CancellationToken, Task<PingProbe>> _sendAsync;
    private readonly ClosableLock _lock = new(typeof(Pinger));

    /// <summary>
    /// Creates a new pinger.
    /// </summary>
    public Pinger()
    {
        var ping = new Ping();
        _ping = ping;
        _send = (host, timeout) => ToProbe(ping.Send(host, timeout));
        _sendAsync = async (host, timeout, cancellationToken) =>
            ToProbe(
                await ping.SendPingAsync(host, TimeSpan.FromMilliseconds(timeout), cancellationToken: cancellationToken)
                    .ConfigureAwait(false)
            );

        static PingProbe ToProbe(PingReply reply) => new(reply.Status, reply.Address, reply.RoundtripTime);
    }

    /// <summary>
    /// Creates a pinger that sends through the caller's functions.
    /// </summary>
    internal Pinger(Func<string, int, PingProbe> send, Func<string, int, CancellationToken, Task<PingProbe>> sendAsync)
    {
        _send = send;
        _sendAsync = sendAsync;
    }

    /// <inheritdoc />
    public int Ping(string host, int attempts = 3, int timeout = NetConstants.PingDefaultTimeout)
    {
        // Ping is not for several callers at a time.
        _lock.Enter();
        try
        {
            long totalTime = 0;
            for (int i = 0; i < attempts; i++)
            {
                try
                {
                    var reply = _send(host, timeout);
                    if (reply.Status == IPStatus.Success)
                    {
                        totalTime += reply.RoundtripTime;
                    }
                    else
                    {
                        return NetConstants.PingFailedValue;
                    }
                }
                catch (Exception) // Fix #9: Use typed catch instead of bare catch.
                {
                    // The disposal breaks a ping off, which says nothing about the host.
                    _lock.ThrowIfClosed();
                    return NetConstants.PingFailedValue;
                }
            }
            return (int)(totalTime / attempts);
        }
        finally
        {
            _lock.Leave();
        }
    }

    /// <inheritdoc />
    public async Task<int> PingAsync(
        string host,
        int attempts = 3,
        int timeout = NetConstants.PingDefaultTimeout,
        CancellationToken cancellationToken = default
    )
    {
        await _lock.EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            long totalTime = 0;
            for (int i = 0; i < attempts; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    var reply = await _sendAsync(host, timeout, cancellationToken).ConfigureAwait(false);
                    if (reply.Status == IPStatus.Success)
                    {
                        totalTime += reply.RoundtripTime;
                    }
                    else
                    {
                        return NetConstants.PingFailedValue;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception) // Fix #9: Use typed catch instead of bare catch.
                {
                    // The disposal breaks a ping off, which says nothing about the host.
                    _lock.ThrowIfClosed();
                    return NetConstants.PingFailedValue;
                }
            }
            return (int)(totalTime / attempts);
        }
        finally
        {
            _lock.Leave();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _lock.Dispose();
        _ping?.Dispose();
    }
}
