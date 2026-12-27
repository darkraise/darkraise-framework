namespace Darkraise.Net.Http.Internal;

/// <summary>Compares two URLs by their origin: scheme, host and port (RFC 9110, section 4.3.1).</summary>
internal static class UriOrigin
{
    /// <summary>Whether both URLs name the same origin; a relative one names none.</summary>
    public static bool IsSame(Uri left, Uri right) =>
        left.IsAbsoluteUri
        && right.IsAbsoluteUri
        && left.Scheme == right.Scheme
        && left.Port == right.Port
        && IsSameHost(left, right);

    /// <summary>
    /// Whether what was meant for <paramref name="from"/> may go to <paramref name="to"/>: within one origin, and from
    /// <c>http</c> to <c>https</c> on the same host with the default port on both sides, which is how a server upgrades.
    /// </summary>
    public static bool MayCarryCredentials(Uri from, Uri to) =>
        IsSame(from, to)
        || (
            from.IsAbsoluteUri
            && to.IsAbsoluteUri
            && from.Scheme == Uri.UriSchemeHttp
            && to.Scheme == Uri.UriSchemeHttps
            && from.IsDefaultPort
            && to.IsDefaultPort
            && IsSameHost(from, to)
        );

    private static bool IsSameHost(Uri left, Uri right) =>
        string.Equals(left.IdnHost, right.IdnHost, StringComparison.OrdinalIgnoreCase);
}
