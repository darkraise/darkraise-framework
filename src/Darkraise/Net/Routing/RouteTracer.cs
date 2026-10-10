using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;

namespace Darkraise.Net.Routing;

/// <summary>
/// Performs continuous route tracing (traceroute) to a destination.
/// </summary>
public sealed class RouteTracer : IDisposable
{
    private readonly RouteTracingOptions _options;
    private readonly byte[] _buffer;
    private IPAddress? _destinationAddress;
    private CancellationTokenSource? _cts;
    private Task? _probeTask;
    private readonly ConcurrentDictionary<int, Ping> _pingers = [];
    private readonly ConcurrentDictionary<int, Task> _probeTasks = [];
    private readonly ConcurrentDictionary<int, HopInfo> _hops = [];
    private readonly ConcurrentDictionary<IPAddress, string> _dnsCache = [];
    private int _destinationReachedTtl = -1;
    private bool _disposed;

    /// <summary>
    /// Creates a new route tracer with the specified options.
    /// </summary>
    /// <param name="options">The tracing options.</param>
    public RouteTracer(RouteTracingOptions options)
    {
        _options = options;
        _buffer = Encoding.ASCII.GetBytes(options.BufferData ?? new string('a', options.BufferSize));
    }

    /// <summary>
    /// Gets the current hop information.
    /// </summary>
    public IReadOnlyList<HopInfo> Hops => [.. _hops.Values.OrderBy(h => h.Ttl)];

    /// <summary>
    /// Gets whether the tracer is currently running.
    /// </summary>
    public bool IsRunning => _probeTask is not null && !_probeTask.IsCompleted;

    /// <summary>
    /// Gets the resolved destination address.
    /// </summary>
    public IPAddress? Destination => _destinationAddress;

    /// <summary>
    /// Starts the route tracing.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="InvalidOperationException">Thrown if already running.</exception>
    /// <exception cref="ArgumentException">Thrown if destination cannot be resolved.</exception>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (IsRunning)
            throw new InvalidOperationException("Tracer is already running.");

        // Resolve destination
        _destinationAddress = await ResolveAddressAsync(_options.Destination, cancellationToken);

        // Start continuous probing
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _probeTask = RunProbesAsync(_cts.Token);
    }

    /// <summary>
    /// Stops the route tracing.
    /// </summary>
    public async Task StopAsync()
    {
        if (!IsRunning)
            return;

        _cts?.Cancel();
        try
        {
            if (_probeTask is not null)
                await _probeTask;
        }
        catch (OperationCanceledException)
        {
            // Expected
        }

        _cts?.Dispose();
        _cts = null;
        _probeTask = null;
    }

    /// <summary>
    /// Polls for results at the specified interval.
    /// </summary>
    /// <param name="intervalMs">The polling interval in milliseconds.</param>
    /// <param name="progress">Progress reporter for hop updates.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task PollResultsAsync(
        int intervalMs,
        IProgress<IReadOnlyList<HopInfo>> progress,
        CancellationToken cancellationToken
    )
    {
        if (!IsRunning)
            throw new InvalidOperationException("Tracer is not running.");

        while (!cancellationToken.IsCancellationRequested && IsRunning)
        {
            await Task.Delay(intervalMs, cancellationToken);
            progress.Report(Hops);
        }
    }

    private static async Task<IPAddress> ResolveAddressAsync(string destination, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(destination, out var address))
            return address;

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(destination, cancellationToken);
            return addresses.FirstOrDefault() ?? throw new ArgumentException($"Cannot resolve destination: {destination}");
        }
        catch (Exception ex) when (ex is not ArgumentException)
        {
            throw new ArgumentException($"Cannot resolve destination: {destination}", ex);
        }
    }

    private async Task<string?> ResolveDnsAsync(IPAddress address, CancellationToken cancellationToken)
    {
        if (_dnsCache.TryGetValue(address, out var cached))
            return cached;

        try
        {
            var entry = await Dns.GetHostEntryAsync(address.ToString(), cancellationToken);
            var hostname = entry.HostName;
            _dnsCache[address] = hostname;
            return hostname;
        }
        catch
        {
            return address.ToString();
        }
    }

    private async Task RunProbesAsync(CancellationToken cancellationToken)
    {
        for (int hop = 1; hop <= _options.MaxHops; hop++)
        {
            if (hop > 1)
                await Task.Delay(30, cancellationToken); // Stagger probe starts

            var hopInfo = new HopInfo { Ttl = hop, LastUpdatedAt = DateTime.Now };
            _hops[hop] = hopInfo;

            var hopTask = ContinuousProbeAsync(hop, cancellationToken);
            _probeTasks[hop] = hopTask;

            // Clean up task reference when hop task completes (keep hop data for results)
            _ = hopTask.ContinueWith(
                t =>
                {
                    _probeTasks.TryRemove(hop, out _);
                },
                TaskScheduler.Default
            );
        }

        // WhenAll rethrows the FIRST fault and leaves the rest unobserved. Await each probe
        // individually so one failing hop neither hides the others nor escapes through
        // StopAsync, which only expects cancellation.
        foreach (var (hop, task) in _probeTasks.ToArray())
        {
            try
            {
                await task;
            }
            catch (OperationCanceledException)
            {
                // Expected on stop.
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning($"Route probe for hop {hop} failed: {ex.Message}");
            }
        }
    }

    private async Task<int> ContinuousProbeAsync(int ttl, CancellationToken cancellationToken)
    {
        var pinger = _pingers.GetOrAdd(ttl, _ => new Ping());
        var pingOptions = new PingOptions(ttl, true);
        var hopInfo = _hops[ttl];
        var isFirstProbe = true;

        while (!cancellationToken.IsCancellationRequested)
        {
            await ProbeOnceAsync(pinger, hopInfo, pingOptions, isFirstProbe, cancellationToken);
            isFirstProbe = false;

            if (hopInfo.IsDestination && ttl != _destinationReachedTtl)
                break;

            if (_options.ContinuousMode || !hopInfo.IsDestination)
                await Task.Delay(_options.ProbeIntervalMs, cancellationToken);
        }

        return ttl;
    }

    private async Task ProbeOnceAsync(
        Ping pinger,
        HopInfo hopInfo,
        PingOptions pingOptions,
        bool isFirstProbe,
        CancellationToken cancellationToken
    )
    {
        var sentAt = DateTime.Now;
        hopInfo.LastSentAt = sentAt;

        var reply = await pinger.SendPingAsync(
            _destinationAddress!,
            TimeSpan.FromMilliseconds(_options.TimeoutMs),
            _buffer,
            pingOptions,
            cancellationToken
        );

        var receivedAt = DateTime.Now;

        if (_options.LogPingHistory)
        {
            hopInfo.Stats.Add(
                new HopStats
                {
                    SentAt = sentAt,
                    ReceivedAt = receivedAt,
                    Status = reply.Status,
                    RoundtripTime = reply.RoundtripTime,
                }
            );
        }

        if (reply.Status is IPStatus.Success or IPStatus.TtlExpired)
        {
            hopInfo.IsReachable = true;
            hopInfo.IncrementSent();
            hopInfo.IncrementReceived();
            hopInfo.LastReceivedAt = receivedAt;

            if (reply.Address is not null && (hopInfo.Address is null || !hopInfo.Address.Equals(reply.Address)))
            {
                hopInfo.Address = reply.Address;

                if (isFirstProbe)
                {
                    _ = Task.Run(
                        async () =>
                        {
                            hopInfo.HostName = await ResolveDnsAsync(reply.Address, cancellationToken);
                        },
                        cancellationToken
                    );
                }
            }

            hopInfo.UpdateRtt(reply.RoundtripTime);

            // Check if destination reached
            if (reply.Status == IPStatus.Success && reply.Address?.Equals(_destinationAddress) == true)
            {
                hopInfo.IsDestination = true;
                if (_destinationReachedTtl == -1)
                    _destinationReachedTtl = hopInfo.Ttl;
            }
        }
        else
        {
            hopInfo.IncrementSent();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;

        _cts?.Cancel();
        _cts?.Dispose();

        foreach (var pinger in _pingers.Values)
            pinger.Dispose();

        _pingers.Clear();
        _disposed = true;
    }
}
