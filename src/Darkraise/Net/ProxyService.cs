using System.Net;
using Darkraise.Logging;
using Darkraise.Net.Models;

namespace Darkraise.Net;

/// <summary>
/// Service for managing proxy rotation with automatic provider failover.
/// </summary>
public sealed class ProxyService : IDisposable
{
    private readonly IPinger _pinger;
    private readonly ISimpleLogger? _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);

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
    {
        _pinger = pinger;
        _logger = loggerFactory?.CreateLogger<ProxyService>();
        _activeProviders = [.. ProxyProviderRegistry.RegisteredProviders];
    }

    /// <summary>
    /// Gets a new proxy that responds within the specified ping time.
    /// </summary>
    /// <param name="maxPing">Maximum acceptable ping time in milliseconds.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A WebProxy instance for the selected proxy.</returns>
    /// <exception cref="InvalidOperationException">Thrown when no proxy is available.</exception>
    public async Task<WebProxy> GetNewProxyAsync(int maxPing = 1000, CancellationToken cancellationToken = default)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var proxy = await NextProxyAsync(cancellationToken);
            var ping = await _pinger.PingAsync(proxy.Host, 1, maxPing, cancellationToken);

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
    /// Gets the next available proxy, fetching from providers if needed.
    /// </summary>
    private async Task<ProxyModel> NextProxyAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_proxies.Count == 0 || _currentProxyIndex >= _proxies.Count)
            {
                await FetchProxiesAsync(cancellationToken);
            }

            var proxy = _proxies[_currentProxyIndex];
            _currentProxyIndex++;

            return proxy;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Fetches proxies from the current provider, rotating through providers on failure.
    /// </summary>
    private async Task FetchProxiesAsync(CancellationToken cancellationToken)
    {
        if (_activeProviders.Count == 0)
        {
            throw new InvalidOperationException("No proxy providers available. Register providers using ProxyProviderRegistry.");
        }

        while (_activeProviders.Count > 0 && !cancellationToken.IsCancellationRequested)
        {
            var providerName = _activeProviders[_currentProviderIndex];
            var provider = ProxyProviderRegistry.Get(providerName);

            if (provider is null)
            {
                _logger?.Warning($"Provider '{providerName}' not found in registry, removing");
                RemoveCurrentProvider();
                continue;
            }

            _logger?.Debug($"Fetching proxies from provider '{providerName}'");

            var result = await provider.GetProxiesAsync(cancellationToken);

            var proxies = result.Proxies.Where(p => p.Host != "0.0.0.0").ToList();
            if (result.IsProviderAlive && proxies.Count > 0)
            {
                _proxies = proxies;
                _currentProxyIndex = 0;
                _logger?.Information($"Fetched {_proxies.Count} proxies from '{providerName}'");

                // Move to next provider for next fetch
                _currentProviderIndex = (_currentProviderIndex + 1) % _activeProviders.Count;
                return;
            }

            var reason =
                result.IsProviderAlive && result.Proxies.Count > 0
                    ? "it returned only 0.0.0.0 hosts"
                    : result.ErrorMessage ?? "no proxies returned";
            _logger?.Warning($"Provider '{providerName}' failed: {reason}");
            RemoveCurrentProvider();
        }

        cancellationToken.ThrowIfCancellationRequested();

        throw new InvalidOperationException("All proxy providers have failed.");
    }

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
        _lock.Wait();
        try
        {
            _activeProviders = [.. ProxyProviderRegistry.RegisteredProviders];
            _proxies.Clear();
            _currentProxyIndex = 0;
            _currentProviderIndex = 0;
            _logger?.Information($"ProxyService reset, {_activeProviders.Count} providers available");
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose() => _lock.Dispose();
}
