using System.Diagnostics.CodeAnalysis;
using Darkraise.Web.Bindings;

namespace Darkraise.Web.Networking;

/// <summary>
/// An origin (HTML §7.1.1): the scheme, host and port that web pages of one server share, or an opaque one, which is the
/// same as itself alone: that of a local file, of markup loaded without an address and of a <c>data:</c> address.
/// </summary>
public sealed class WebOrigin : IEquatable<WebOrigin>
{
    private static long _lastOpaqueId;

    private readonly string? _text;

    private WebOrigin(string? text, string scheme, string host, int port)
    {
        _text = text;
        (Scheme, Host, Port) = (scheme, host, port);
        OpaqueId = text is null ? Interlocked.Increment(ref _lastOpaqueId) : 0;
    }

    /// <summary>Gets the number that an opaque origin has alone in this process; 0 for any other.</summary>
    internal long OpaqueId { get; }

    /// <summary>Gets <c>http</c> or <c>https</c>; empty for an opaque origin.</summary>
    public string Scheme { get; }

    /// <summary>Gets the host, in lower case and an international one in its ASCII form; empty for an opaque origin.</summary>
    public string Host { get; }

    /// <summary>Gets the port, the scheme's own when the address gives none; 0 for an opaque origin.</summary>
    public int Port { get; }

    /// <summary>Gets whether the origin is opaque.</summary>
    [MemberNotNullWhen(false, nameof(_text))]
    public bool IsOpaque => _text is null;

    /// <summary>Gets the origin of an address.</summary>
    /// <param name="address">The address.</param>
    /// <returns>Its origin; a new opaque one when it is not an http or https address.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="address"/> is null.</exception>
    public static WebOrigin Of(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return WebAddress.Parse(address, null) is { Scheme: "http" or "https", Hostname: { Length: > 0 } host } parsed
            ? new WebOrigin(parsed.Origin, parsed.Scheme, host, parsed.Port ?? (parsed.Scheme == "https" ? 443 : 80))
            : CreateOpaque();
    }

    /// <summary>Creates an opaque origin, which equals no other.</summary>
    /// <returns>The origin.</returns>
    public static WebOrigin CreateOpaque() => new(null, "", "", 0);

    /// <inheritdoc/>
    public bool Equals(WebOrigin? other) => ReferenceEquals(this, other) || !IsOpaque && _text == other?._text;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as WebOrigin);

    /// <inheritdoc/>
    public override int GetHashCode() =>
        IsOpaque ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this) : _text.GetHashCode(StringComparison.Ordinal);

    /// <summary>Writes the origin as an <c>Origin</c> header does: <c>https://host:8080</c>, or <c>null</c> for an opaque one.</summary>
    /// <returns>The text.</returns>
    public override string ToString() => _text ?? "null";
}
