using System.Net;
using System.Runtime.ExceptionServices;
using Darkraise.Logging;
using Darkraise.Net.Models;

namespace Darkraise.Net;

/// <summary>
/// Service for managing proxy rotation with automatic provider failover.
/// </summary>
public sealed class ProxyService : IDisposable
{
    /// <summary>How often one call asks the same provider: one that gives a proxy for each request gets that many tries.</summary>
    private const int MostRequestsOfACall = 10;

    private readonly IPinger _pinger;
    private readonly ISimpleLogger? _logger;
    private readonly Func<IReadOnlyList<string>> _providerNames;
    private readonly Func<string, IProxyProvider?> _findProvider;
    private readonly ClosableLock _lock = new(typeof(ProxyService));

    private List<string> _activeProviders;
    private List<ProxyModel> _proxies = [];
    private int _currentProxyIndex;
    private int _currentProviderIndex;

    /// <summary>
    /// Creates a new ProxyService instance.
    /// </summary>
    /// <param name="pinger">The pinger for checking proxy availability.</param>
    /// <param name="loggerFactory">Optional logger factory.</param>
    public ProxyService(IPinger pinger, ISimpleLoggerFactory? loggerFactory = null)
        : this(pinger, loggerFactory, () => ProxyProviderRegistry.RegisteredProviders, ProxyProviderRegistry.Get) { }

    /// <summary>
    /// Creates a service that asks the caller's providers in place of the registered ones.
    /// </summary>
    internal ProxyService(IPinger pinger, ISimpleLoggerFactory? loggerFactory, IReadOnlyList<IProxyProvider> providers)
        : this(
            pinger,
            loggerFactory,
            () => [.. providers.Select(provider => provider.Name)],
            name => providers.FirstOrDefault(provider => provider.Name == name)
        ) { }

    private ProxyService(
        IPinger pinger,
        ISimpleLoggerFactory? loggerFactory,
        Func<IReadOnlyList<string>> providerNames,
        Func<string, IProxyProvider?> findProvider
    )
    {
        _pinger = pinger;
        _logger = loggerFactory?.CreateLogger<ProxyService>();
        _providerNames = providerNames;
        _findProvider = findProvider;
        _activeProviders = [.. providerNames()];
    }

    /// <summary>
    /// Gets a new proxy that responds within the specified ping time.
    /// </summary>
    /// <remarks>
    /// A call pings each proxy once at most and asks each provider ten times at most, and no more once its answer held
    /// nothing new. A provider that fails is not asked again until <see cref="Reset"/>; one that throws is passed over for
    /// this call alone.
    /// </remarks>
    /// <param name="maxPing">Maximum acceptable ping time in milliseconds.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A WebProxy instance for the selected proxy.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when no proxy is available. When no provider gave a list and one threw, its exception is thrown instead.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The service was disposed before the call got its turn.</exception>
    public async Task<WebProxy> GetNewProxyAsync(int maxPing = 1000, CancellationToken cancellationToken = default)
    {
        var call = new Call();
        while (!cancellationToken.IsCancellationRequested)
        {
            var proxy = await NextProxyAsync(call, cancellationToken).ConfigureAwait(false);
            var ping = await _pinger.PingAsync(proxy.Host, 1, maxPing, cancellationToken).ConfigureAwait(false);

            if (ping <= maxPing)
            {
                _logger?.Debug($"Selected proxy {proxy.Host}:{proxy.Port} with ping {ping}ms");
                return proxy.ToWebProxy();
            }

            _logger?.Debug($"Proxy {proxy.Host}:{proxy.Port} ping {ping}ms exceeds max {maxPing}ms, skipping");
        }

        throw new OperationCanceledException(cancellationToken);
    }

    /// <summary>
    /// Gets the next proxy that the call has not tried, fetching from providers if needed.
    /// </summary>
    private async Task<ProxyModel> NextProxyAsync(Call call, CancellationToken cancellationToken)
    {
        await _lock.EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            while (true)
            {
                while (_currentProxyIndex < _proxies.Count)
                {
                    var proxy = _proxies[_currentProxyIndex++];
                    if (call.Tried.Add((proxy.Host, proxy.Port)))
                        return proxy;
                }

                await FetchProxiesAsync(call, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _lock.Leave();
        }
    }

    /// <summary>
    /// Fetches a list with a proxy that the call has not tried, from the current provider or one after it.
    /// </summary>
    private async Task FetchProxiesAsync(Call call, CancellationToken cancellationToken)
    {
        if (_activeProviders.Count == 0 && call.Requests.Count == 0)
        {
            throw new InvalidOperationException(
                "No proxy providers available. Register providers using ProxyProviderRegistry and call Reset."
            );
        }

        while (MoveToProviderFor(call) && !cancellationToken.IsCancellationRequested)
        {
            var providerName = _activeProviders[_currentProviderIndex];
            var provider = _findProvider(providerName);

            if (provider is null)
            {
                _logger?.Warning($"Provider '{providerName}' not found in registry, removing");
                RemoveCurrentProvider();
                continue;
            }

            _logger?.Debug($"Fetching proxies from provider '{providerName}'");
            call.Requests[providerName] = call.Requests.GetValueOrDefault(providerName) + 1;

            GetProxiesResult result;
            try
            {
                result = await provider.GetProxiesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                _logger?.Warning($"Provider '{providerName}' threw and is passed over: {exception.Message}", exception);
                call.FirstException ??= exception;
                call.Finished.Add(providerName);
                MoveToNextProvider();
                continue;
            }

            var proxies = result.Proxies.Where(p => p.Host != "0.0.0.0" && p.Port is >= 1 and <= 65535).ToList();
            if (result.IsProviderAlive && proxies.Count > 0)
            {
                call.HadList = true;
                MoveToNextProvider();
                if (proxies.All(p => call.Tried.Contains((p.Host, p.Port))))
                {
                    call.Finished.Add(providerName);
                    continue;
                }

                _proxies = proxies;
                _currentProxyIndex = 0;
                _logger?.Information($"Fetched {_proxies.Count} proxies from '{providerName}'");
                return;
            }

            var reason =
                !result.IsProviderAlive || result.Proxies.Count == 0 ? result.ErrorMessage ?? "no proxies returned"
                : result.Proxies.All(p => p.Host == "0.0.0.0") ? "it returned only 0.0.0.0 hosts"
                : "it returned only 0.0.0.0 hosts and impossible ports";
            _logger?.Warning($"Provider '{providerName}' failed: {reason}");
            RemoveCurrentProvider();
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (!call.HadList && call.FirstException is { } first)
            ExceptionDispatchInfo.Throw(first);
        throw new InvalidOperationException(
            call.Tried.Count == 0
                ? "All proxy providers have failed."
                : $"None of the {call.Tried.Count} proxies that were tried answered in time, and no provider has another one."
        );
    }

    /// <summary>
    /// Goes on to the next provider that the call may still ask, the current one first. False when there is none.
    /// </summary>
    private bool MoveToProviderFor(Call call)
    {
        for (var turn = 0; turn < _activeProviders.Count; turn++)
        {
            var name = _activeProviders[_currentProviderIndex];
            if (!call.Finished.Contains(name) && call.Requests.GetValueOrDefault(name) < MostRequestsOfACall)
                return true;
            MoveToNextProvider();
        }
        return false;
    }

    private void MoveToNextProvider() => _currentProviderIndex = (_currentProviderIndex + 1) % _activeProviders.Count;

    private void RemoveCurrentProvider()
    {
        _activeProviders.RemoveAt(_currentProviderIndex);
        if (_currentProviderIndex >= _activeProviders.Count && _activeProviders.Count > 0)
        {
            _currentProviderIndex = 0;
        }
    }

    /// <summary>
    /// Resets the service, re-enabling all registered providers.
    /// </summary>
    public void Reset()
    {
        _lock.Enter();
        try
        {
            _activeProviders = [.. _providerNames()];
            _proxies.Clear();
            _currentProxyIndex = 0;
            _currentProviderIndex = 0;
            _logger?.Information($"ProxyService reset, {_activeProviders.Count} providers available");
        }
        finally
        {
            _lock.Leave();
        }
    }

    /// <summary>
    /// Ends the calls that wait for another one's fetch, with an <see cref="ObjectDisposedException"/>. Providers and the
    /// pinger are not disposed.
    /// </summary>
    public void Dispose() => _lock.Dispose();

    /// <summary>What one call of <see cref="GetNewProxyAsync"/> has done so far.</summary>
    private sealed class Call
    {
        public HashSet<(string Host, int Port)> Tried { get; } = [];

        /// <summary>How often each provider was asked, by its name.</summary>
        public Dictionary<string, int> Requests { get; } = new(StringComparer.Ordinal);

        /// <summary>The providers that threw or had nothing new.</summary>
        public HashSet<string> Finished { get; } = new(StringComparer.Ordinal);

        public Exception? FirstException { get; set; }

        /// <summary>Whether a provider gave a list, new or not.</summary>
        public bool HadList { get; set; }
    }
}
