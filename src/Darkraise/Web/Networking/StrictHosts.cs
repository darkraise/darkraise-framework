namespace Darkraise.Web.Networking;

/// <summary>
/// The hosts that asked for https alone with <c>Strict-Transport-Security</c> (RFC 6797), kept in memory: an http address of
/// one is asked for over https, so that nobody on the way can answer in its place. Every member may be called from any thread.
/// </summary>
internal sealed class StrictHosts(TimeProvider clock, int most = 2000)
{
    private static readonly TimeSpan MaxLifetime = TimeSpan.FromDays(730);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Rule> _rules = new(StringComparer.Ordinal);

    /// <summary>Takes what a host said over https.</summary>
    /// <param name="host">The host as <see cref="WebOrigin.Host"/> gives it.</param>
    /// <param name="header">The header's value; one without a lifetime says nothing.</param>
    public void Take(string host, string header)
    {
        TimeSpan? lifetime = null;
        bool hasSubdomains = false;
        foreach (string directive in header.Split(';'))
        {
            string[] parts = directive.Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts[0].Equals("includeSubDomains", StringComparison.OrdinalIgnoreCase))
                hasSubdomains = true;
            else if (parts.Length == 2 && parts[0].Equals("max-age", StringComparison.OrdinalIgnoreCase))
                lifetime ??= CacheControl.Seconds(parts[1].Trim('"'));
        }
        // A certificate for a number is rare, and the standard leaves it out.
        if (lifetime is not { } lasting || PublicSuffixes.IsNumber(host))
            return;
        host = host.TrimEnd('.');
        lock (_gate)
        {
            _rules.Remove(host);
            if (lasting <= TimeSpan.Zero)
                return;
            if (_rules.Count >= most)
                _rules.Remove(_rules.MinBy(static rule => rule.Value.Ends).Key);
            _rules[host] = new Rule(clock.GetUtcNow() + (lasting < MaxLifetime ? lasting : MaxLifetime), hasSubdomains);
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
                if (_rules.TryGetValue(at, out Rule rule) && rule.Ends > now && (rule.HasSubdomains || at.Length == name.Length))
                    return true;
                if (!at.Contains('.'))
                    return false;
            }
        }
    }

    private readonly record struct Rule(DateTimeOffset Ends, bool HasSubdomains);
}
