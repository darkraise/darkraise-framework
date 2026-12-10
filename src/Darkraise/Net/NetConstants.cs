namespace Darkraise.Net;

/// <summary>
/// Constants for the Darkraise.Net namespace.
/// </summary>
public static class NetConstants
{
    /// <summary>
    /// Default proxy response timeout in milliseconds.
    /// </summary>
    public const int ProxyDefaultTimeout = 300;

    /// <summary>
    /// Default ping timeout in milliseconds.
    /// </summary>
    public const int PingDefaultTimeout = 120;

    /// <summary>
    /// Default number of requests per proxy before rotation.
    /// </summary>
    public const int RequestsPerProxy = 200;

    /// <summary>
    /// Value returned when ping fails.
    /// </summary>
    public const int PingFailedValue = 99999;

    /// <summary>
    /// Default User-Agent for Darkraise HTTP clients.
    /// </summary>
    public const string DefaultUserAgent = "Darkraise/1.0";

    /// <summary>
    /// Browser-like User-Agent string used by proxy list providers that require it to bypass bot detection.
    /// </summary>
    public const string BrowserUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";

    internal static readonly TimeSpan DefaultPooledConnectionLifetime = TimeSpan.FromMinutes(2);
}
