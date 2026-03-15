namespace Darkraise.Net;

/// <summary>
/// Configuration options for ProxyService.
/// </summary>
public sealed class ProxyServiceOptions
{
    /// <summary>
    /// Gets or sets the maximum acceptable ping time in milliseconds. Default is 1000.
    /// </summary>
    public int MaxPing { get; set; } = 1000;

    /// <summary>
    /// Gets or sets the number of requests to make per proxy before rotation. Default is 10.
    /// </summary>
    public int RequestCountPerProxy { get; set; } = 10;

    /// <summary>
    /// Gets or sets the HTTP request timeout in seconds. Default is 30.
    /// </summary>
    public int HttpTimeoutSeconds { get; set; } = 30;
}
