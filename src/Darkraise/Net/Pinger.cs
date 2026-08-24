using System.Net.NetworkInformation;

namespace Darkraise.Net;

/// <summary>
/// Default implementation of IPinger using ICMP ping.
/// </summary>
public sealed class Pinger : IPinger, IDisposable
{
    private readonly Ping _ping = new();
    private readonly SemaphoreSlim _lock = new(1, 1);
    private bool _disposed;

    /// <inheritdoc />
    public int Ping(string host, int attempts = 3, int timeout = NetConstants.PingDefaultTimeout)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // Fix #4: Acquire the lock to prevent concurrent use of _ping, which is not
        // thread-safe. The async path already locks; the sync path must do the same.
        _lock.Wait();
        try
        {
            long totalTime = 0;
            for (int i = 0; i < attempts; i++)
            {
                try
                {
                    var reply = _ping.Send(host, timeout);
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
                    return NetConstants.PingFailedValue;
                }
            }
            return (int)(totalTime / attempts);
        }
        finally
        {
            _lock.Release();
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
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _lock.WaitAsync(cancellationToken);
        try
        {
            long totalTime = 0;
            for (int i = 0; i < attempts; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    var reply = await _ping.SendPingAsync(
                        host,
                        TimeSpan.FromMilliseconds(timeout),
                        cancellationToken: cancellationToken
                    );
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
                    return NetConstants.PingFailedValue;
                }
            }
            return (int)(totalTime / attempts);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_disposed)
        {
            _ping.Dispose();
            _lock.Dispose();
            _disposed = true;
        }
    }
}
