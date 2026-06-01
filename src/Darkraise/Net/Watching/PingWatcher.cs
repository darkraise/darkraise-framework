using System.Net.NetworkInformation;
using System.Text;

namespace Darkraise.Net.Watching;

/// <summary>
/// Watches a host by continuously pinging it and collecting statistics.
/// </summary>
public sealed class PingWatcher : IDisposable
{
    private readonly Ping _ping = new();
    private readonly PingWatcherOptions _options;
    private readonly byte[] _buffer;
    private CancellationTokenSource? _cts;
    private PingWatchResult _result = new();
    private Task? _watchTask;
    private bool _disposed;

    /// <summary>
    /// Creates a new ping watcher with the specified options.
    /// </summary>
    /// <param name="options">The watcher options.</param>
    public PingWatcher(PingWatcherOptions options)
    {
        _options = options;
        _buffer = Encoding.ASCII.GetBytes(new string('a', options.BufferSize));
    }

    /// <summary>
    /// Creates a new ping watcher with default options.
    /// </summary>
    public PingWatcher()
        : this(new PingWatcherOptions()) { }

    /// <summary>
    /// Gets the watcher options.
    /// </summary>
    public PingWatcherOptions Options => _options;

    /// <summary>
    /// Gets whether the watcher is currently running.
    /// </summary>
    public bool IsRunning => _watchTask is not null && !_watchTask.IsCompleted;

    /// <summary>
    /// Gets the current result snapshot.
    /// </summary>
    public PingWatchResult CurrentResult => _result;

    /// <summary>
    /// Starts watching the specified target.
    /// </summary>
    /// <param name="target">The target to ping.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task StartAsync(PingTarget target, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (IsRunning)
            throw new InvalidOperationException("Watcher is already running. Call StopAsync first.");

        var pingOptions = new PingOptions();
        _result = new PingWatchResult { Hostname = target.Host };
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        _watchTask = Task.Run(
            async () =>
            {
                var destination = target.GetDestination();

                while (!_cts.Token.IsCancellationRequested)
                {
                    try
                    {
                        var reply = await _ping.SendPingAsync(
                            destination,
                            TimeSpan.FromMilliseconds(_options.TimeoutMs),
                            _buffer,
                            pingOptions,
                            _cts.Token
                        );

                        if (reply.Status == IPStatus.Success)
                        {
                            _result.RecordSuccess(reply.Address, reply.RoundtripTime);
                        }
                        else
                        {
                            _result.RecordFailure();
                        }
                    }
                    catch (PingException)
                    {
                        _result.RecordFailure();
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    if (!_options.ContinuousMode)
                        break;

                    await Task.Delay(_options.IntervalMs, _cts.Token);
                }
            },
            _cts.Token
        );

        return Task.CompletedTask;
    }

    /// <summary>
    /// Starts watching the specified host or IP address.
    /// </summary>
    /// <param name="hostOrIp">The hostname or IP address to ping.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task StartAsync(string hostOrIp, CancellationToken cancellationToken = default)
    {
        return StartAsync(PingTarget.Parse(hostOrIp), cancellationToken);
    }

    /// <summary>
    /// Polls for results at the configured interval.
    /// </summary>
    /// <param name="progress">Progress reporter for result updates.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task PollResultsAsync(IProgress<PingWatchResult>? progress = null, CancellationToken cancellationToken = default)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested && IsRunning)
            {
                await Task.Delay(_options.PollingIntervalMs, cancellationToken);
                progress?.Report(_result);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected
        }
    }

    /// <summary>
    /// Stops watching.
    /// </summary>
    public async Task StopAsync()
    {
        if (!IsRunning)
            return;

        _cts?.Cancel();
        try
        {
            if (_watchTask is not null)
                await _watchTask;
        }
        catch (OperationCanceledException)
        {
            // Expected
        }

        _cts?.Dispose();
        _cts = null;
        _watchTask = null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;

        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _ping.Dispose();
        _disposed = true;
    }
}
