using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using Darkraise.Net.Watching;

namespace Darkraise.Net.Routing;

/// <summary>
/// Performs continuous route tracing (traceroute) to a destination.
/// </summary>
/// <remarks>
/// A probe that the system cannot send counts as lost. .NET gives the answer of a router no time, so the tracer measures the
/// round-trip time of every hop before the destination itself.
/// </remarks>
public sealed class RouteTracer : IDisposable
{
    private readonly RouteTracingOptions _options;
    private readonly Func<IPAddress, int, CancellationToken, Task<PingProbe>> _send;
    private readonly DnsLookup _lookup;
    private readonly TimeProvider _timeProvider;

    // Held for the fields below, and never while something is awaited.
    private readonly Lock _gate = new();
    private TraceRun? _run;
    private CancellationTokenSource? _cts;
    private Task? _probeTask;
    private bool _starting;
    private bool _disposed;

    /// <summary>
    /// Creates a new route tracer with the specified options.
    /// </summary>
    /// <param name="options">The tracing options.</param>
    public RouteTracer(RouteTracingOptions options)
        : this(options, (address, ttl, data, token) => PingAsync(options, address, ttl, data, token)) { }

    internal RouteTracer(RouteTracingOptions options, Func<IPAddress, int, byte[]?, CancellationToken, Task<PingProbe>> ping)
        : this(options, WithPayload(options, ping), DnsLookup.System, TimeProvider.System) { }

    internal RouteTracer(
        RouteTracingOptions options,
        Func<IPAddress, int, CancellationToken, Task<PingProbe>> send,
        DnsLookup lookup,
        TimeProvider timeProvider
    )
    {
        _options = options;
        _send = send;
        _lookup = lookup;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Gets the hops of the current run, or of the last one. Hops beyond the destination are among them.
    /// </summary>
    public IReadOnlyList<HopInfo> Hops => _run is { } run ? [.. run.Hops.Values.OrderBy(h => h.Ttl)] : [];

    /// <summary>
    /// Gets whether the tracer is currently running.
    /// </summary>
    public bool IsRunning => _probeTask is { IsCompleted: false };

    /// <summary>
    /// Gets the resolved destination address.
    /// </summary>
    public IPAddress? Destination => _run?.Destination;

    /// <summary>
    /// Starts the route tracing. What a run before has found is forgotten once the destination is resolved.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="InvalidOperationException">Thrown if already running, or if another start still resolves the destination.</exception>
    /// <exception cref="ArgumentException">Thrown if destination cannot be resolved.</exception>
    /// <exception cref="ObjectDisposedException">Thrown if the tracer is disposed, also while the destination is resolved.</exception>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_starting || IsRunning)
                throw new InvalidOperationException("Tracer is already running.");

            _starting = true;
        }

        try
        {
            var destination = await ResolveAddressAsync(_options.Destination, cancellationToken).ConfigureAwait(false);

            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                // That of a run which ended by itself.
                _cts?.Dispose();
                _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _run = new TraceRun(destination);
                _probeTask = RunProbesAsync(_run, _cts.Token);
            }
        }
        finally
        {
            lock (_gate)
                _starting = false;
        }
    }

    /// <summary>
    /// Stops the route tracing.
    /// </summary>
    public async Task StopAsync()
    {
        Task? task;
        CancellationTokenSource? source;
        lock (_gate)
        {
            task = _probeTask;
            source = _cts;
        }

        if (task is null or { IsCompleted: true })
            return;

        source?.Cancel();
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected
        }

        lock (_gate)
        {
            // Another start may have come since the run ended.
            if (_probeTask != task)
                return;

            _cts?.Dispose();
            _cts = null;
            _probeTask = null;
        }
    }

    /// <summary>
    /// Polls for results at the specified interval, until the trace ends. The reports come on the caller's context.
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

        // A trace that ends by itself while a report is made is reported once more: that report lacked what was found last.
        var wasRunning = true;
        while (!cancellationToken.IsCancellationRequested && (IsRunning || (wasRunning && HasEndedByItself)))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(intervalMs), _timeProvider, cancellationToken).ConfigureAwait(true);
            wasRunning = IsRunning;
            progress.Report(Hops);
        }
    }

    // Not by a stop, a dispose or the token of its start.
    private bool HasEndedByItself
    {
        get
        {
            lock (_gate)
                return _probeTask is { IsCompleted: true } && _cts is { IsCancellationRequested: false };
        }
    }

    private static Func<IPAddress, int, CancellationToken, Task<PingProbe>> WithPayload(
        RouteTracingOptions options,
        Func<IPAddress, int, byte[]?, CancellationToken, Task<PingProbe>> ping
    )
    {
        var payload = new ProbePayload(Encoding.ASCII.GetBytes(options.BufferData ?? new string('a', options.BufferSize)));
        return (address, ttl, token) => payload.SendAsync(data => ping(address, ttl, data, token));
    }

    private static async Task<PingProbe> PingAsync(
        RouteTracingOptions options,
        IPAddress address,
        int ttl,
        byte[]? data,
        CancellationToken cancellationToken
    )
    {
        using var ping = new Ping();
        var timeout = TimeSpan.FromMilliseconds(options.TimeoutMs);
        var reply = await ping.SendPingAsync(address, timeout, data, new PingOptions(ttl, true), cancellationToken)
            .ConfigureAwait(false);
        return new PingProbe(reply.Status, reply.Address, reply.RoundtripTime);
    }

    private async Task<IPAddress> ResolveAddressAsync(string destination, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(destination, out var address))
            return address;

        try
        {
            var addresses = await _lookup.Addresses(destination, cancellationToken).ConfigureAwait(false);
            return addresses.FirstOrDefault() ?? throw new ArgumentException($"Cannot resolve destination: {destination}");
        }
        catch (Exception ex) when (ex is not ArgumentException)
        {
            throw new ArgumentException($"Cannot resolve destination: {destination}", ex);
        }
    }

    private async Task ResolveNameAsync(TraceRun run, HopInfo hop, IPAddress address, CancellationToken cancellationToken)
    {
        if (!run.Names.TryGetValue(address, out var name))
        {
            try
            {
                name = await _lookup.Name(address, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                name = address.ToString();
            }

            run.Names[address] = name;
        }

        run.SetName(hop, address, name);
    }

    private async Task RunProbesAsync(TraceRun run, CancellationToken cancellationToken)
    {
        var probes = new List<Task>();
        for (int ttl = 1; ttl <= _options.MaxHops; ttl++)
        {
            if (ttl > 1)
                await Task.Delay(TimeSpan.FromMilliseconds(30), _timeProvider, cancellationToken).ConfigureAwait(false); // Stagger probe starts

            var hop = new HopInfo { Ttl = ttl, LastUpdatedAt = Now };
            run.Hops[ttl] = hop;
            probes.Add(ProbeHopAsync(run, hop, cancellationToken));
        }

        // WhenAll rethrows the FIRST fault and leaves the rest unobserved. Await each probe
        // individually so one failing hop neither hides the others nor escapes through
        // StopAsync, which only expects cancellation.
        for (var index = 0; index < probes.Count; index++)
        {
            try
            {
                await probes[index].ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on stop.
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning($"Route probe for hop {index + 1} failed: {ex.Message}");
            }
        }

        // A trace that ends by itself ends with the names of its hops. The system looks at no token while it looks one up.
        await Task.WhenAll(run.Namings).WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private async Task ProbeHopAsync(TraceRun run, HopInfo hop, CancellationToken cancellationToken)
    {
        var interval = TimeSpan.FromMilliseconds(_options.ProbeIntervalMs);
        var answeredByDestination = false;

        // A hop beyond the destination has no more to say once the destination has answered it.
        while (!cancellationToken.IsCancellationRequested && !(answeredByDestination && run.IsBeyondDestination(hop)))
        {
            answeredByDestination |= await ProbeOnceAsync(run, hop, cancellationToken).ConfigureAwait(false);

            if (_options.ContinuousMode)
            {
                await Task.Delay(interval, _timeProvider, cancellationToken).ConfigureAwait(false);
                continue;
            }

            // The answer of the destination ends the pause, and with it the hop: each has had its probe by now.
            await run
                .DestinationAnswered.WaitAsync(interval, _timeProvider, cancellationToken)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (run.DestinationAnswered.IsCompleted)
                return;
        }
    }

    // Tells whether the destination answered.
    private async Task<bool> ProbeOnceAsync(TraceRun run, HopInfo hop, CancellationToken cancellationToken)
    {
        var sentAt = Now;
        var started = _timeProvider.GetTimestamp();
        hop.LastSentAt = sentAt;

        PingProbe reply;
        try
        {
            reply = await _send(run.Destination, hop.Ttl, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is PingException or PlatformNotSupportedException)
        {
            reply = new PingProbe(IPStatus.Unknown, null, 0);
        }

        var receivedAt = Now;

        // The system names a router's answer TimeExceeded where it pings through its own program.
        var fromRouter = reply.Status is IPStatus.TtlExpired or IPStatus.TimeExceeded;
        if (fromRouter)
            reply = reply with { RoundtripTime = (long)_timeProvider.GetElapsedTime(started).TotalMilliseconds };

        if (_options.LogPingHistory)
        {
            hop.Stats.Add(
                new HopStats
                {
                    SentAt = sentAt,
                    ReceivedAt = receivedAt,
                    Status = reply.Status,
                    RoundtripTime = reply.RoundtripTime,
                }
            );
        }

        hop.LastStatus = reply.Status;
        hop.LastUpdatedAt = receivedAt;
        hop.IncrementSent();
        if (reply.Status != IPStatus.Success && !fromRouter)
            return false;

        hop.IsReachable = true;
        hop.IncrementReceived();
        hop.LastReceivedAt = receivedAt;
        hop.UpdateRtt(reply.RoundtripTime);

        if (reply.Address is { } address && run.SetAddress(hop, address))
        {
            var naming = Task.Run(() => ResolveNameAsync(run, hop, address, cancellationToken), cancellationToken);
            if (!_options.ContinuousMode)
                run.Namings.Add(naming);
        }

        if (reply.Status != IPStatus.Success || reply.Address?.Equals(run.Destination) != true)
            return false;

        run.SetDestination(hop);
        return true;
    }

    private DateTime Now => _timeProvider.GetUtcNow().LocalDateTime;

    /// <inheritdoc />
    public void Dispose()
    {
        CancellationTokenSource? source;
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            source = _cts;
            _cts = null;
        }

        source?.Cancel();
        source?.Dispose();
    }

    // What one run finds. A probe that comes back after the next run has begun still writes here.
    private sealed class TraceRun(IPAddress destination)
    {
        private readonly Lock _gate = new();
        private readonly TaskCompletionSource _destinationAnswered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private HopInfo? _destinationHop;

        public IPAddress Destination => destination;

        public ConcurrentDictionary<int, HopInfo> Hops { get; } = [];

        public ConcurrentDictionary<IPAddress, string> Names { get; } = [];

        // The lookups that a trace which ends by itself waits for. None of them faults.
        public ConcurrentBag<Task> Namings { get; } = [];

        public Task DestinationAnswered => _destinationAnswered.Task;

        // The destination is the lowest hop that it answered.
        public void SetDestination(HopInfo hop)
        {
            lock (_gate)
            {
                if (_destinationHop is null || hop.Ttl < _destinationHop.Ttl)
                {
                    _destinationHop?.IsDestination = false;
                    _destinationHop = hop;
                    hop.IsDestination = true;
                }
            }

            _destinationAnswered.TrySetResult();
        }

        public bool IsBeyondDestination(HopInfo hop)
        {
            lock (_gate)
                return _destinationHop is { } found && hop.Ttl > found.Ttl;
        }

        // Tells whether the hop had another address. The name of that one goes with it.
        public bool SetAddress(HopInfo hop, IPAddress address)
        {
            lock (_gate)
            {
                if (address.Equals(hop.Address))
                    return false;

                hop.HostName = null;
                hop.Address = address;
                return true;
            }
        }

        public void SetName(HopInfo hop, IPAddress address, string name)
        {
            lock (_gate)
            {
                if (address.Equals(hop.Address))
                    hop.HostName = name;
            }
        }
    }
}
