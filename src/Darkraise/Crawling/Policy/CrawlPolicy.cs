using System.Net;
using System.Net.Sockets;
using Darkraise.Crawling.Models;

namespace Darkraise.Crawling.Policy;

public sealed record CrawlPolicyDecision(bool IsAllowed, string? Reason)
{
    public static CrawlPolicyDecision Allow() => new(true, null);

    public static CrawlPolicyDecision Deny(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new(false, reason);
    }
}

public sealed class CrawlPolicy
{
    private static readonly IReadOnlySet<string> DefaultAllowedContentTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "text/html", "application/xhtml+xml" };

    private CrawlPolicy(
        IReadOnlySet<string> allowedHosts,
        string userAgent,
        bool allowHttp,
        bool robotsRequired,
        int maxBodyBytes,
        int maxRedirects,
        TimeSpan requestTimeout,
        TimeSpan minimumHostInterval,
        IReadOnlySet<string> allowedContentTypes)
    {
        AllowedHosts = allowedHosts;
        UserAgent = userAgent;
        AllowHttp = allowHttp;
        RobotsRequired = robotsRequired;
        MaxBodyBytes = maxBodyBytes;
        MaxRedirects = maxRedirects;
        RequestTimeout = requestTimeout;
        MinimumHostInterval = minimumHostInterval;
        AllowedContentTypes = allowedContentTypes;
    }

    public IReadOnlySet<string> AllowedHosts { get; }

    public string UserAgent { get; }

    public bool AllowHttp { get; }

    public bool RobotsRequired { get; }

    public int MaxBodyBytes { get; }

    public int MaxRedirects { get; }

    public TimeSpan RequestTimeout { get; }

    public TimeSpan MinimumHostInterval { get; }

    public IReadOnlySet<string> AllowedContentTypes { get; }

    public static CrawlPolicy Create(
        IEnumerable<string> allowedHosts,
        string userAgent,
        bool allowHttp = false,
        bool robotsRequired = true,
        int maxBodyBytes = 1_048_576,
        int maxRedirects = 3,
        TimeSpan? requestTimeout = null,
        TimeSpan? minimumHostInterval = null,
        IEnumerable<string>? allowedContentTypes = null)
    {
        ArgumentNullException.ThrowIfNull(allowedHosts);
        ArgumentException.ThrowIfNullOrWhiteSpace(userAgent);
        if (maxBodyBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxBodyBytes));
        if (maxRedirects < 0)
            throw new ArgumentOutOfRangeException(nameof(maxRedirects));

        var timeout = requestTimeout ?? TimeSpan.FromSeconds(20);
        if (timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(requestTimeout));

        var interval = minimumHostInterval ?? TimeSpan.FromSeconds(3);
        if (interval < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(minimumHostInterval));

        var normalizedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawHost in allowedHosts)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(rawHost);
            var host = rawHost.Trim().TrimEnd('.').ToLowerInvariant();
            if (host == "*" || host.Contains(':') || Uri.CheckHostName(host) is UriHostNameType.Unknown)
                throw new ArgumentException("Allowed hosts must be exact DNS host names without a port.", nameof(allowedHosts));
            if (!normalizedHosts.Add(host))
                throw new ArgumentException("Allowed hosts must be distinct.", nameof(allowedHosts));
        }

        if (normalizedHosts.Count == 0)
            throw new ArgumentException("At least one allowed host is required.", nameof(allowedHosts));

        var normalizedContentTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawContentType in allowedContentTypes ?? DefaultAllowedContentTypes)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(rawContentType);
            normalizedContentTypes.Add(rawContentType.Trim().ToLowerInvariant());
        }

        if (normalizedContentTypes.Count == 0)
            throw new ArgumentException("At least one allowed content type is required.", nameof(allowedContentTypes));

        return new CrawlPolicy(
            normalizedHosts,
            userAgent.Trim(),
            allowHttp,
            robotsRequired,
            maxBodyBytes,
            maxRedirects,
            timeout,
            interval,
            normalizedContentTypes);
    }

    public CrawlPolicyDecision ValidateRequest(CrawlRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var uri = request.Uri;

        if (!uri.IsAbsoluteUri)
            return CrawlPolicyDecision.Deny("The request URI is not absolute.");
        if (uri.UserInfo.Length > 0)
            return CrawlPolicyDecision.Deny("Credential-bearing URLs are not allowed.");
        if (!uri.IsDefaultPort)
            return CrawlPolicyDecision.Deny("Non-default request URI ports are not allowed.");
        if (uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
        }
        else if (AllowHttp && uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
        }
        else
        {
            return CrawlPolicyDecision.Deny("The request URI scheme is not allowed.");
        }

        var host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
        if (!AllowedHosts.Contains(host))
            return CrawlPolicyDecision.Deny("The request URI host is not in the policy allow-list.");
        if (uri.IsLoopback || IsPrivateOrReservedLiteral(host))
            return CrawlPolicyDecision.Deny("Loopback and private-network literal addresses are not allowed.");

        return CrawlPolicyDecision.Allow();
    }

    private static bool IsPrivateOrReservedLiteral(string host)
    {
        if (!IPAddress.TryParse(host, out var address))
            return false;

        if (address.AddressFamily == AddressFamily.InterNetworkV6 && address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
            return true;

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] is 0 or 10 or >= 224
                || (bytes[0] == 100 && bytes[1] is >= 64 and <= 127)
                || (bytes[0] == 169 && bytes[1] == 254)
                || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                || (bytes[0] == 192 && bytes[1] is 0 or 2 or 168)
                || (bytes[0] == 198 && bytes[1] is 18 or 19)
                || (bytes[0] == 198 && bytes[1] == 51)
                || (bytes[0] == 203 && bytes[1] == 0 && bytes[2] == 113);
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || (bytes[0] & 0xfe) == 0xfc;
        }

        return true;
    }
}
