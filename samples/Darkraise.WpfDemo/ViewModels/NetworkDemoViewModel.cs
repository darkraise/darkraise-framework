using System.Collections.ObjectModel;
using System.Windows.Input;
using Darkraise.Net;
using Darkraise.Net.Routing;
using Darkraise.Net.Watching;
using Darkraise.WpfEx;

namespace Darkraise.WpfDemo.ViewModels;

public class NetworkDemoViewModel : DarkraiseScreen
{
    private string _pingHost = "8.8.8.8";
    private string _pingResult = "";
    private string _dnsHost = "google.com";
    private string _dnsResult = "";
    private string _watchHost = "8.8.8.8";
    private string _watchStats = "";
    private bool _isWatching;
    private string _traceHost = "google.com";
    private string _traceResult = "";
    private bool _isTracing;

    private PingWatcher? _pingWatcher;
    private CancellationTokenSource? _watchCts;
    private RouteTracer? _routeTracer;
    private CancellationTokenSource? _traceCts;

    public NetworkDemoViewModel()
    {
        DisplayName = "Network";
    }

    public string PingHost
    {
        get => _pingHost;
        set => Set(ref _pingHost, value);
    }

    public string PingResult
    {
        get => _pingResult;
        set => Set(ref _pingResult, value);
    }

    public string DnsHost
    {
        get => _dnsHost;
        set => Set(ref _dnsHost, value);
    }

    public string DnsResult
    {
        get => _dnsResult;
        set => Set(ref _dnsResult, value);
    }

    public string WatchHost
    {
        get => _watchHost;
        set => Set(ref _watchHost, value);
    }

    public string WatchStats
    {
        get => _watchStats;
        set => Set(ref _watchStats, value);
    }

    public bool IsWatching
    {
        get => _isWatching;
        set => Set(ref _isWatching, value);
    }

    public string TraceHost
    {
        get => _traceHost;
        set => Set(ref _traceHost, value);
    }

    public string TraceResult
    {
        get => _traceResult;
        set => Set(ref _traceResult, value);
    }

    public bool IsTracing
    {
        get => _isTracing;
        set => Set(ref _isTracing, value);
    }

    public ICommand PingCommand => new RelayCommand(DoPing);
    public ICommand DnsResolveCommand => new RelayCommand(DoDnsResolve);
    public ICommand StartWatchCommand => new RelayCommand(() => !IsWatching, StartWatch);
    public ICommand StopWatchCommand => new RelayCommand(() => IsWatching, StopWatch);
    public ICommand StartTraceCommand => new RelayCommand(() => !IsTracing, StartTrace);
    public ICommand StopTraceCommand => new RelayCommand(() => IsTracing, StopTrace);

    private async void DoPing()
    {
        if (string.IsNullOrWhiteSpace(PingHost))
        {
            PingResult = "Please enter a host.";
            return;
        }

        PingResult = $"Pinging {PingHost}...";
        try
        {
            using var pinger = new Pinger();
            var ms = await pinger.PingAsync(PingHost);
            PingResult = ms >= 0
                ? $"Reply from {PingHost}: avg={ms}ms (3 attempts)"
                : $"Ping to {PingHost} failed (timeout or unreachable)";
        }
        catch (Exception ex)
        {
            PingResult = $"Ping error: {ex.Message}";
        }
    }

    private async void DoDnsResolve()
    {
        if (string.IsNullOrWhiteSpace(DnsHost))
        {
            DnsResult = "Please enter a host or IP.";
            return;
        }

        DnsResult = $"Resolving {DnsHost}...";
        try
        {
            var result = await DnsHelper.ResolveAsync(DnsHost);
            DnsResult = $"Hostname: {result.Hostname ?? "(none)"}\nIP Address: {result.Address}";
        }
        catch (Exception ex)
        {
            DnsResult = $"DNS error: {ex.Message}";
        }
    }

    private async void StartWatch()
    {
        if (string.IsNullOrWhiteSpace(WatchHost)) return;

        IsWatching = true;
        WatchStats = $"Starting ping watch on {WatchHost}...";

        _pingWatcher = new PingWatcher(new PingWatcherOptions
        {
            IntervalMs = 1000,
            TimeoutMs = 3000,
            ContinuousMode = true,
            PollingIntervalMs = 1000
        });

        _watchCts = new CancellationTokenSource();

        try
        {
            await _pingWatcher.StartAsync(WatchHost, _watchCts.Token);
            await _pingWatcher.PollResultsAsync(
                new Progress<PingWatchResult>(r =>
                {
                    System.Windows.Application.Current.Dispatcher.Invoke(() =>
                    {
                        WatchStats = $"Host: {r.Hostname} ({r.Destination})\n" +
                                     $"Sent: {r.PacketsSent}  Received: {r.PacketsReceived}\n" +
                                     $"Loss: {r.LossPercent:F1}%\n" +
                                     $"Last: {r.LastRtt}ms  Avg: {r.AvgRtt:F1}ms\n" +
                                     $"Best: {(r.BestRtt == long.MaxValue ? 0 : r.BestRtt)}ms  Worst: {(r.WorstRtt == long.MinValue ? 0 : r.WorstRtt)}ms";
                    });
                }),
                _watchCts.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            WatchStats += $"\nError: {ex.Message}";
        }
    }

    private async void StopWatch()
    {
        _watchCts?.Cancel();
        if (_pingWatcher != null)
        {
            await _pingWatcher.StopAsync();
            _pingWatcher.Dispose();
            _pingWatcher = null;
        }

        _watchCts?.Dispose();
        _watchCts = null;
        IsWatching = false;
        WatchStats += "\n\nStopped.";
    }

    private async void StartTrace()
    {
        if (string.IsNullOrWhiteSpace(TraceHost)) return;

        IsTracing = true;
        TraceResult = $"Tracing route to {TraceHost}...";

        _routeTracer = new RouteTracer(new RouteTracingOptions
        {
            Destination = TraceHost,
            MaxHops = 30,
            TimeoutMs = 3000,
            ContinuousMode = false
        });

        _traceCts = new CancellationTokenSource();

        try
        {
            await _routeTracer.StartAsync(_traceCts.Token);
            await _routeTracer.PollResultsAsync(
                1000,
                new Progress<IReadOnlyList<HopInfo>>(hops =>
                {
                    System.Windows.Application.Current.Dispatcher.Invoke(() =>
                    {
                        var lines = new List<string> { $"Route to {TraceHost} ({_routeTracer.Destination}):", "" };
                        foreach (var hop in hops)
                        {
                            var rtt = hop.IsReachable ? $"{hop.AvgRtt:F1}ms" : "*";
                            lines.Add($"  {hop.Ttl,2}  {hop.GetDisplayName(),-40}  {rtt,8}  Loss: {hop.LossPercent:F1}%");
                        }

                        TraceResult = string.Join("\n", lines);
                    });
                }),
                _traceCts.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            TraceResult += $"\nError: {ex.Message}";
        }
        finally
        {
            IsTracing = false;
        }
    }

    private async void StopTrace()
    {
        _traceCts?.Cancel();
        if (_routeTracer != null)
        {
            await _routeTracer.StopAsync();
            _routeTracer.Dispose();
            _routeTracer = null;
        }

        _traceCts?.Dispose();
        _traceCts = null;
        IsTracing = false;
        TraceResult += "\n\nStopped.";
    }

    protected override async Task OnDeactivateAsync(bool close, CancellationToken cancellationToken)
    {
        if (close)
        {
            StopWatch();
            StopTrace();
        }

        await base.OnDeactivateAsync(close, cancellationToken);
    }
}
