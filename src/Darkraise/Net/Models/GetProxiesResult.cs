namespace Darkraise.Net.Models;

/// <summary>
/// Result of a proxy provider fetch operation.
/// </summary>
public sealed class GetProxiesResult
{
    /// <summary>
    /// Gets or sets the list of fetched proxies.
    /// </summary>
    public List<ProxyModel> Proxies { get; init; } = [];

    /// <summary>
    /// Gets or sets whether the provider is alive and responding.
    /// </summary>
    public bool IsProviderAlive { get; init; } = true;

    /// <summary>
    /// Gets or sets an optional error message if the provider failed.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Creates a failed result.
    /// </summary>
    public static GetProxiesResult Failed(string? errorMessage = null) =>
        new() { IsProviderAlive = false, ErrorMessage = errorMessage };

    /// <summary>
    /// Creates a successful result with proxies.
    /// </summary>
    public static GetProxiesResult Success(List<ProxyModel> proxies) =>
        new() { IsProviderAlive = true, Proxies = proxies };
}
