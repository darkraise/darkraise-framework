using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>
/// What a directive of a Content-Security-Policy names: places, nonces, hashes and keywords (CSP 3 §2.3.1), and what they let
/// through (§6.7). It does not change, so any thread may ask it.
/// </summary>
internal sealed class SourceList
{
    // More than a server sends; a longer list lets nothing through.
    internal const int MostSources = 1000;

    private static readonly SearchValues<char> InHost = SearchValues.Create("abcdefghijklmnopqrstuvwxyz0123456789-");
    private static readonly SearchValues<char> InScheme = SearchValues.Create("abcdefghijklmnopqrstuvwxyz0123456789+-.");
    private static readonly SearchValues<char> InBase64 = SearchValues.Create(
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789+/-_"
    );

    private readonly List<Place> _places = [];
    private readonly HashSet<string> _nonces = new(StringComparer.Ordinal);
    private readonly HashSet<string> _hashes = new(StringComparer.Ordinal);
    private readonly bool _isAnywhere;
    private readonly bool _isSelf;
    private readonly bool _isInline;
    private readonly bool _isForAttributes;

    // A scheme alone has no host. Without a scheme it is the page's; without a port it is the scheme's own.
    private readonly record struct Place(string? Scheme, string? Host, string? Port, string Path);

    /// <summary>Reads the words of a directive behind its name.</summary>
    public SourceList(ReadOnlySpan<string> words)
    {
        if (words.Length > MostSources)
            return;
        foreach (string word in words)
            switch (word.ToLowerInvariant())
            {
                case "*":
                    _isAnywhere = true;
                    break;
                case "'self'":
                    _isSelf = true;
                    break;
                case "'unsafe-inline'":
                    _isInline = true;
                    break;
                case "'unsafe-hashes'":
                    _isForAttributes = true;
                    break;
                case "'strict-dynamic'":
                    IsStrictDynamic = true;
                    break;
                case "'unsafe-eval'":
                    AllowsCode = true;
                    break;
                case "'trusted-types-eval'":
                    AllowsTrustedCode = true;
                    break;
                case "'report-sample'":
                    TellsSamples = true;
                    break;
                case ['\'', .., '\''] quoted:
                    TakeQuoted(word[1..^1], quoted[1..^1]);
                    break;
                case var place:
                    if (PlaceOf(word, place) is { } read)
                        _places.Add(read);
                    break;
            }
    }

    /// <summary>Gets whether a script that the parser did not put there is allowed, and places do not count for scripts.</summary>
    public bool IsStrictDynamic { get; }

    /// <summary>Gets whether a text may become code.</summary>
    public bool AllowsCode { get; }

    /// <summary>Gets whether a text may become code where the page has to check each.</summary>
    public bool AllowsTrustedCode { get; }

    /// <summary>Gets whether the start of a refused text is told with the refusal.</summary>
    public bool TellsSamples { get; }

    /// <summary>Whether an address is at one of the places (CSP 3 §6.7.2.7).</summary>
    /// <param name="address">The address.</param>
    /// <param name="self">The address of the page that the policy came with.</param>
    /// <param name="isRedirected">Whether a redirect led there, whose path then does not count: it would tell where it led.</param>
    public bool Matches(WebAddress address, WebAddress self, bool isRedirected)
    {
        if (_isAnywhere && (address.Scheme is "http" or "https" || address.Scheme == self.Scheme))
            return true;
        if (_isSelf && IsSelf(address, self))
            return true;
        foreach (Place place in _places)
            if (IsAt(place, address, self, isRedirected))
                return true;
        return false;
    }

    public bool HasNonce(string nonce) => nonce.Length > 0 && _nonces.Contains(nonce);

    /// <summary>Whether all hashes that an element's <c>integrity</c> gives are named (CSP 3 §6.7.2.4).</summary>
    public bool HasHashes(string? integrity)
    {
        if (_hashes.Count == 0 || integrity is null)
            return false;
        bool isAny = false;
        foreach ((string algorithm, string hash) in SubresourceIntegrity.HashesOf(integrity))
        {
            if (!_hashes.Contains($"{algorithm}-{hash}"))
                return false;
            isAny = true;
        }
        return isAny;
    }

    /// <summary>Whether a text that stands in the markup may run or style (CSP 3 §6.7.3.3).</summary>
    /// <param name="text">The text.</param>
    /// <param name="isElement">Whether an element holds it, and no attribute or address.</param>
    /// <param name="isScript">Whether it is a script and no style.</param>
    /// <param name="nonce">The element's nonce, or "".</param>
    /// <param name="isByParser">Whether the parser put the element there.</param>
    public bool AllowsInline(string text, bool isElement, bool isScript, string nonce, bool isByParser)
    {
        if (_isInline && _nonces.Count == 0 && _hashes.Count == 0 && !(isScript && IsStrictDynamic))
            return true;
        if (!isElement)
            return _isForAttributes && HasHashOf(text);
        return HasNonce(nonce) || isScript && IsStrictDynamic && !isByParser || HasHashOf(text);
    }

    private bool HasHashOf(string text)
    {
        if (_hashes.Count == 0)
            return false;
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return Has("sha256", SHA256.HashData) || Has("sha384", SHA384.HashData) || Has("sha512", SHA512.HashData);

        bool Has(string algorithm, Func<byte[], byte[]> hash) =>
            _hashes.Any(named => named.StartsWith(algorithm, StringComparison.Ordinal))
            && _hashes.Contains($"{algorithm}-{Convert.ToBase64String(hash(bytes))}");
    }

    private void TakeQuoted(string word, string lower)
    {
        int dash = word.IndexOf('-');
        if (dash < 0 || !IsBase64(word.AsSpan(dash + 1)))
            return;
        string value = word[(dash + 1)..];
        if (lower.StartsWith("nonce-", StringComparison.Ordinal))
            _nonces.Add(value);
        else if (lower[..dash] is "sha256" or "sha384" or "sha512")
            _hashes.Add($"{lower[..dash]}-{value.Replace('-', '+').Replace('_', '/')}");
    }

    private static bool IsBase64(ReadOnlySpan<char> text)
    {
        ReadOnlySpan<char> digits = text.TrimEnd('=');
        return digits.Length > 0 && text.Length - digits.Length <= 2 && !digits.ContainsAnyExcept(InBase64);
    }

    // Null for a word that the grammar does not know, which names nothing.
    private static Place? PlaceOf(string word, string lower)
    {
        if (lower.EndsWith(':'))
            return IsScheme(lower.AsSpan(0, lower.Length - 1)) ? new Place(lower[..^1], null, null, "") : null;
        int mark = lower.IndexOf("://", StringComparison.Ordinal);
        string? scheme = mark < 0 ? null : lower[..mark];
        int start = mark < 0 ? 0 : mark + 3;
        int slash = lower.IndexOf('/', start);
        string path = slash < 0 ? "" : word[slash..];
        string host = lower[start..(slash < 0 ? lower.Length : slash)];
        string? port = null;
        if (host.IndexOf(':') is >= 0 and var colon)
            (host, port) = (host[..colon], host[(colon + 1)..]);
        return
            (scheme is null || IsScheme(scheme))
            && IsHost(host)
            && port is null or "*" or { Length: > 0 and < 6 }
            && (port is null or "*" || !port.AsSpan().ContainsAnyExceptInRange('0', '9'))
            && !path.StartsWith("//", StringComparison.Ordinal)
            && path.AsSpan().IndexOfAny('?', '#') < 0
            ? new Place(scheme, host, port?.TrimStart('0'), path)
            : null;
    }

    private static bool IsScheme(ReadOnlySpan<char> text) => text is [>= 'a' and <= 'z', ..] && !text.ContainsAnyExcept(InScheme);

    private static bool IsHost(string text)
    {
        if (text == "*")
            return true;
        ReadOnlySpan<char> rest = text.StartsWith("*.", StringComparison.Ordinal) ? text.AsSpan(2) : text;
        rest = rest is [.. var name, '.'] ? name : rest;
        if (rest.IsEmpty)
            return false;
        foreach (Range label in rest.Split('.'))
            if (rest[label].IsEmpty || rest[label].ContainsAnyExcept(InHost))
                return false;
        return true;
    }

    private static bool IsAt(in Place place, WebAddress address, WebAddress self, bool isRedirected) =>
        IsSchemeFor(place.Scheme ?? self.Scheme, address.Scheme)
        && (
            place.Host is not { } host
            || address.Hostname is { Length: > 0 } name
                && IsHostFor(host, name)
                && IsPortFor(place.Port, address)
                && (isRedirected || IsPathFor(place.Path, address.Path))
        );

    // A place of an insecure scheme is the same place over a secure one.
    private static bool IsSchemeFor(string named, string scheme) =>
        named == scheme
        || named switch
        {
            "http" => scheme == "https",
            "ws" => scheme is "wss" or "http" or "https",
            "wss" => scheme == "https",
            _ => false,
        };

    private static bool IsHostFor(string named, string host) =>
        named == "*"
        || (
            named.StartsWith("*.", StringComparison.Ordinal) ? host.EndsWith(named[1..], StringComparison.Ordinal) : named == host
        );

    // Port 80 of a place is 443 once it is asked over a secure scheme.
    private static bool IsPortFor(string? named, WebAddress address) =>
        named is null
            ? address.Port is null
            : named == "*"
                || named == PortOf(address).ToString(CultureInfo.InvariantCulture)
                || named == "80" && address is { Port: null, Scheme: "https" or "wss" };

    private static int PortOf(WebAddress address) => address.Port ?? (address.Scheme is "https" or "wss" ? 443 : 80);

    // CSP 3 §6.7.2.12: one that ends in a slash names all below it. Both are read once, side by side.
    private static bool IsPathFor(string named, string path)
    {
        if (named.Length == 0 || named == "/")
            return true;
        int i = 0;
        int j = 0;
        while (i < named.Length && j < path.Length)
            if ((named[i] == '/') != (path[j] == '/') || Next(named, ref i) != Next(path, ref j))
                return false;
        return i == named.Length && (j == path.Length || named.EndsWith('/'));
    }

    private static int Next(string text, ref int at)
    {
        if (text[at] == '%' && at + 2 < text.Length && char.IsAsciiHexDigit(text[at + 1]) && char.IsAsciiHexDigit(text[at + 2]))
        {
            at += 3;
            return Convert.FromHexString(text.AsSpan(at - 2, 2))[0];
        }
        return text[at++];
    }

    private static bool IsSelf(WebAddress address, WebAddress self) =>
        address.Hostname is { Length: > 0 }
        && address.Hostname == self.Hostname
        && address.Port == self.Port
        && (
            address.Scheme == self.Scheme || address.Scheme is "https" or "wss" || address.Scheme == "ws" && self.Scheme == "http"
        );
}
