using System.Text;

namespace Darkraise.Web.Networking;

/// <summary>
/// The hosts that asked for https alone with <c>Strict-Transport-Security</c> (RFC 6797): an http address of one is asked for
/// over https, so that nobody on the way can answer in its place. Every member may be called from any thread.
/// </summary>
internal sealed class StrictHosts(TimeProvider clock, int most = 2000)
{
    private static readonly TimeSpan MaxLifetime = TimeSpan.FromDays(730);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Rule> _rules = new(StringComparer.Ordinal);

    /// <summary>Takes what a host said over https.</summary>
    /// <param name="host">The host as <see cref="WebOrigin.Host"/> gives it.</param>
    /// <param name="header">The value of its first such header; one that is not written as the standard has it says nothing.</param>
    public void Take(string host, string header)
    {
        // A certificate for a number is rare, and the standard leaves it out.
        if (Parse(header) is not var (lasting, hasSubdomains) || PublicSuffixes.IsNumber(host))
            return;
        host = host.TrimEnd('.');
        DateTimeOffset now = clock.GetUtcNow();
        lock (_gate)
        {
            _rules.Remove(host);
            if (lasting > TimeSpan.Zero)
                Add(new StrictHost(host, now + (lasting < MaxLifetime ? lasting : MaxLifetime), hasSubdomains), now);
        }
    }

    /// <summary>Gets whether a host, or one above it that spoke for those under it, is asked over https alone.</summary>
    public bool Contains(string host)
    {
        string name = host.TrimEnd('.');
        DateTimeOffset now = clock.GetUtcNow();
        lock (_gate)
        {
            if (_rules.Count == 0)
                return false;
            for (string at = name; ; at = at[(at.IndexOf('.') + 1)..])
            {
                if (
                    _rules.TryGetValue(at, out Rule rule)
                    && rule.Host.Ends > now
                    && (rule.Host.HasSubdomains || at.Length == name.Length)
                )
                    return true;
                if (!at.Contains('.'))
                    return false;
            }
        }
    }

    /// <summary>Gets the hosts whose word has not ended, to save them.</summary>
    public IReadOnlyList<StrictHost> Export()
    {
        DateTimeOffset now = clock.GetUtcNow();
        lock (_gate)
            return [.. _rules.Values.Select(static rule => rule.Host).Where(host => host.Ends > now)];
    }

    /// <summary>
    /// Puts saved hosts back. One that no server could have made so, or that has ended, is left out, because the file they come
    /// from may be damaged; what a host has said since stays. Of too many the last ones are taken, as those saved last.
    /// </summary>
    public void Import(IEnumerable<StrictHost> hosts)
    {
        DateTimeOffset now = clock.GetUtcNow();
        lock (_gate)
            foreach (
                StrictHost host in hosts.Where(host => host is not null && host.Ends > now && IsName(host.Host)).TakeLast(most)
            )
                if (!_rules.ContainsKey(host.Host))
                    Add(host.Ends - now > MaxLifetime ? host with { Ends = now + MaxLifetime } : host, now);
    }

    /// <summary>Forgets every host.</summary>
    public void Clear()
    {
        lock (_gate)
            _rules.Clear();
    }

    private static bool IsName(string? host) =>
        host is { Length: > 0 }
        && !host.EndsWith('.')
        && !PublicSuffixes.IsNumber(host)
        && WebOrigin.Of($"https://{host}").Host == host;

    // Too many push out one of the site that has the most of them, so that a site with many names keeps the others' ones.
    private void Add(StrictHost host, DateTimeOffset now)
    {
        if (_rules.Count >= most)
            foreach (string ended in _rules.Where(rule => rule.Value.Host.Ends <= now).Select(rule => rule.Key).ToArray())
                _rules.Remove(ended);
        if (_rules.Count >= most)
            _rules.Remove(
                _rules
                    .Values.GroupBy(static rule => rule.Site)
                    .MaxBy(static site => (site.Count(), -site.Min(static rule => rule.Host.Ends).UtcTicks))!
                    .MinBy(static rule => rule.Host.Ends)
                    .Host.Host
            );
        _rules[host.Host] = new Rule(host, WebSite.OwnerOf(host.Host));
    }

    // §6.1: a header that breaks its grammar, or names a directive twice, is ignored whole.
    private static (TimeSpan Lasting, bool HasSubdomains)? Parse(ReadOnlySpan<char> header)
    {
        TimeSpan? lifetime = null;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (!header.IsEmpty)
        {
            int end = CacheControl.EndOfDirective(header, ';');
            ReadOnlySpan<char> name = header[..end].Trim(" \t");
            header = end == header.Length ? default : header[(end + 1)..];
            if (name.IsEmpty)
                continue;
            string? value = null;
            if (name.IndexOf('=') is >= 0 and var split)
            {
                if (TextOf(name[(split + 1)..].Trim(" \t")) is not { } text)
                    return null;
                value = text;
                name = name[..split].TrimEnd(" \t");
            }
            if (!PageRequestHeaders.IsToken(name) || !names.Add(name.ToString()))
                return null;
            if (name.Equals("includeSubDomains", StringComparison.OrdinalIgnoreCase) && value is not null)
                return null;
            if (name.Equals("max-age", StringComparison.OrdinalIgnoreCase))
            {
                lifetime = CacheControl.Seconds(value);
                if (lifetime is null)
                    return null;
            }
        }
        return lifetime is { } lasting ? (lasting, names.Contains("includeSubDomains")) : null;
    }

    // Of a token, or of a text in quotes, in which a backslash stands before any character.
    private static string? TextOf(ReadOnlySpan<char> value)
    {
        if (PageRequestHeaders.IsToken(value))
            return value.ToString();
        if (value is not ['"', .. var inner, '"'])
            return null;
        var text = new StringBuilder();
        for (int i = 0; i < inner.Length; i++)
        {
            if (inner[i] == '"' || inner[i] == '\\' && ++i == inner.Length)
                return null;
            text.Append(inner[i]);
        }
        return text.ToString();
    }

    private readonly record struct Rule(StrictHost Host, string Site);
}
