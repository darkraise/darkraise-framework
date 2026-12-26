using System.Net;
using System.Net.NetworkInformation;
using System.Text;

namespace Darkraise.Net.Watching;

/// <summary>
/// Watches a host by continuously pinging it and collecting statistics. A ping that the system cannot send counts as lost.
/// </summary>
public sealed class PingWatcher : IDisposable
{
    private readonly Ping? _ping;
    private readonly Func<string, CancellationToken, Task<PingProbe>> _send;
    private readonly PingWatcherOptions _options;
    private readonly TimeProvider _timeProvider;
    private CancellationTokenSource? _cts;
    private PingWatchResult _result = new();
    private Task? _watchTask;
    private bool _disposed;

    /// <summary>
    /// Creates a new ping watcher with the specified options.
    /// </summary>
    /// <param name="options">The watcher options.</param>
    public PingWatcher(PingWatcherOptions options)
        : this(options, new Ping()) { }

    private PingWatcher(PingWatcherOptions options, Ping ping)
        : this(
            options,
            async (destination, data, token) =>
            {
                var timeout = TimeSpan.FromMilliseconds(options.TimeoutMs);
                var reply = await ping.SendPingAsync(destination, timeout, data, new PingOptions(), token).ConfigureAwait(false);
                return new PingProbe(reply.Status, reply.Address, reply.RoundtripTime);
            }
        )
    {
        _ping = ping;
    }

    internal PingWatcher(PingWatcherOptions options, Func<string, byte[]?, CancellationToken, Task<PingProbe>> ping)
    {
        var payload = new ProbePayload(Encoding.ASCII.GetBytes(new string('a', options.BufferSize)));
        _options = options;
        _timeProvider = TimeProvider.System;
        _send = (destination, token) => payload.SendAsync(data => ping(destination, data, token));
    }

    internal PingWatcher(
        PingWatcherOptions options,
        Func<string, CancellationToken, Task<PingProbe>> send,
        TimeProvider? timeProvider = null
    )
    {
        _options = options;
        _send = send;
        _timeProvider = timeProvider ?? TimeProvider.System;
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
    public bool IsRunning => _watchTask is { IsCompleted: false };

    /// <summary>
    /// Gets the current result snapshot.
    /// </summary>
    public PingWatchResult CurrentResult => _result;

    internal Task? WatchTask => _watchTask;

    internal CancellationTokenSource? RunTokenSource => _cts;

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

        _cts?.Dispose();
        _result = new PingWatchResult { Hostname = target.Host };
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = source.Token;
        _cts = source;

        _watchTask = Task.Run(
            async () =>
            {
                var destination = target.GetDestination();

                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        var probe = await _send(destination, token).ConfigureAwait(false);

                        if (probe is { Status: IPStatus.Success, Address: { } address })
                        {
                            _result.RecordSuccess(address, probe.RoundtripTime);
                        }
                        else
                        {
                            _result.RecordFailure();
                        }
                    }
                    catch (Exception ex) when (ex is PingException or PlatformNotSupportedException)
                    {
                        _result.RecordFailure();
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    if (!_options.ContinuousMode)
                        break;

                    await Task.Delay(TimeSpan.FromMilliseconds(_options.IntervalMs), _timeProvider, token).ConfigureAwait(false);
                }
            },
            token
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
    /// Polls for results at the configured interval. The reports come on the caller's context.
    /// </summary>
    /// <param name="progress">Progress reporter for result updates.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task PollResultsAsync(IProgress<PingWatchResult>? progress = null, CancellationToken cancellationToken = default)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested && IsRunning)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(_options.PollingIntervalMs), _timeProvider, cancellationToken)
                    .ConfigureAwait(true);
                progress?.Report(_result);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected
        }
    }

    /// <summary>
    /// Stops watching and waits for the loop to end. A failure of a run that had already ended is not rethrown.
    /// </summary>
    public async Task StopAsync()
    {
        var task = _watchTask;
        var source = _cts;
        if (task is null || source is null)
            return;

        var ended = task.IsCompleted;
        Cancel(source);
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected
        }
        catch when (ended) { }
        finally
        {
            source.Dispose();
            Interlocked.CompareExchange(ref _cts, null, source);
            _ = Interlocked.CompareExchange(ref _watchTask, null, task);
        }
    }

    /// <summary>
    /// Cancels the loop and waits for it to end, for at most the ping timeout plus one second. A loop still
    /// running then is left to end by itself, and what it uses is released when it does. Never throws.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, true))
            return;

        var ping = _ping;
        var task = _watchTask;
        var source = _cts;
        _watchTask = null;
        _cts = null;
        if (task is null || source is null)
        {
            ping?.Dispose();
            return;
        }

        Cancel(source);
        var wait = (int)Math.Clamp(_options.TimeoutMs + 1000L, 0, int.MaxValue);
        if (Task.WaitAny([task], wait) == 0)
            Release(task, source, ping);
        else
            _ = task.ContinueWith(
                ended => Release(ended, source, ping),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
    }

    private static void Cancel(CancellationTokenSource source)
    {
        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // A concurrent StopAsync or Dispose released this run first.
        }
        catch (AggregateException)
        {
            // A callback registered on the run's token threw. Every callback has run, so the loop is cancelled.
        }
    }

    private static void Release(Task ended, CancellationTokenSource source, Ping? ping)
    {
        _ = ended.Exception;
        source.Dispose();
        ping?.Dispose();
    }
}

internal readonly record struct PingProbe(IPStatus Status, IPAddress? Address, long RoundtripTime);
