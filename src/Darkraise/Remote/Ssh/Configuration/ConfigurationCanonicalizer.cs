using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace Darkraise.Remote.Ssh.Configuration;

// CanonicalizeHostname and the options that go with it: a short name becomes the full one that DNS knows, so that blocks and keys
// of the full name count for it.
[Experimental("DRREMOTE001")]
internal static class ConfigurationCanonicalizer
{
    private const int DefaultMaxDots = 1;

    // Whether the host's files ask for it, which reads them a second time even when the name stays as it is.
    public static bool IsOn(ConfigurationState state) =>
        state.Read("CanonicalizeHostname") is { } text
        && (IsAlways(text) || (ConfigurationValues.TryReadFlag(text, out bool flag) && flag));

    // The name to connect to in place of the one in effect: in lower case, an address in the form the system writes it in.
    public static async Task<string> FindNameAsync(ConfigurationState state, CancellationToken cancellationToken)
    {
        if (TryReadAddress(state.HostName, out string? address))
        {
            return address;
        }

        string name = state.HostName.ToLowerInvariant();

        // A proxy looks the name up itself, and may know another one by it.
        if (!IsOn(state) || !(state.IsDirect || IsAlways(state.Read("CanonicalizeHostname")!)))
        {
            return name;
        }

        bool isWhole = name.EndsWith('.');
        if (!isWhole && name.AsSpan().Count('.') > ReadMaxDots(state))
        {
            return await FollowAsync(state, name, cancellationToken).ConfigureAwait(false);
        }

        // The final dot keeps the system from trying suffixes of its own.
        IEnumerable<string> candidates = isWhole ? [name] : ReadDomains(state).Select(domain => $"{name}.{domain}.");
        foreach (string candidate in candidates)
        {
            string found = candidate[..^1];
            if (
                ConfigurationCheck.IsHost(found)
                && await state.Machine.CanonicalName(candidate, cancellationToken).ConfigureAwait(false) is { } canonical
            )
            {
                return Follow(state, found, canonical);
            }
        }

        if (
            state.Find("CanonicalizeFallbackLocal") is { } fallback
            && ConfigurationValues.TryReadFlag(fallback.Arguments[0], out bool isAllowed)
            && !isAllowed
        )
        {
            throw ConfigurationText.Fail(
                fallback,
                $"the host {RemoteText.EscapeShort(name)} was not found in the CanonicalDomains."
            );
        }

        return isWhole ? name : await FollowAsync(state, name, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsAlways(string text) => ConfigurationValues.IsWord(text, "always");

    // An address of IPv6 that names a zone stays as it is, because .NET writes the zone in another way.
    private static bool TryReadAddress(string name, [NotNullWhen(true)] out string? address)
    {
        address = name;
        if (name.AsSpan().IndexOfAny('%', '[', ']') < 0 && IPAddress.TryParse(name, out IPAddress? parsed))
        {
            address = parsed.ToString();
            return true;
        }

        return name.Contains(':');
    }

    private static int ReadMaxDots(ConfigurationState state) =>
        state.Read("CanonicalizeMaxDots") is { } text && ConfigurationCheck.TryReadCount(text, out int count)
            ? count
            : DefaultMaxDots;

    private static IEnumerable<string> ReadDomains(ConfigurationState state) =>
        (state.Find("CanonicalDomains")?.Arguments ?? [])
            .Where(static domain => !ConfigurationCheck.IsNone(domain))
            .Select(static domain => domain.TrimEnd('.').ToLowerInvariant());

    // The name that stays may be an alias too. It is looked up as the connection will look it up.
    private static async Task<string> FollowAsync(ConfigurationState state, string name, CancellationToken cancellationToken) =>
        state.Find("CanonicalizePermittedCNAMEs") is not null
        && await state.Machine.CanonicalName(name, cancellationToken).ConfigureAwait(false) is { } canonical
            ? Follow(state, name, canonical)
            : name;

    // The name that DNS says the host has, where a pair of CanonicalizePermittedCNAMEs lets it.
    private static string Follow(ConfigurationState state, string name, string canonical)
    {
        string target = canonical.TrimEnd('.').ToLowerInvariant();
        if (!ConfigurationCheck.IsDomain(target))
        {
            return name;
        }

        foreach (string pair in state.Find("CanonicalizePermittedCNAMEs")?.Arguments ?? [])
        {
            int colon = pair.IndexOf(':');
            if (
                pair == "*"
                || (
                    colon >= 0
                    && ConfigurationValues.Matches(name, pair[..colon], ignoreCase: true)
                    && ConfigurationValues.Matches(target, pair[(colon + 1)..], ignoreCase: true)
                )
            )
            {
                return target;
            }
        }

        return name;
    }
}
