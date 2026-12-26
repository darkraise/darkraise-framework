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
        && string.Equals(left.IdnHost, right.IdnHost, StringComparison.OrdinalIgnoreCase);
}
