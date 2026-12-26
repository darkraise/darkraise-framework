using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;

namespace Darkraise.Remote.Ssh.Configuration;

// What a Match line comes to. Reason: why it cannot be told whether the line holds, null when it can. WantsFinalPass: whether it
// asks for the second pass.
[Experimental("DRREMOTE001")]
internal readonly record struct ConfigurationMatch(bool IsMatch, bool WantsFinalPass, string? Reason)
{
    private static readonly SearchValues<char> AddressCharacters = SearchValues.Create("0123456789abcdefABCDEF.:");

    // Every criterion has to hold. One that cannot be told, an `exec` or one of a later OpenSSH, counts only when all the others
    // hold. Every criterion is read all the same, because a malformed one is an error wherever it stands.
    public static ConfigurationMatch Read(ConfigurationState state, SshDirective directive, bool isFinalPass)
    {
        IReadOnlyList<string> arguments = directive.Arguments;
        bool isMatch = true;
        bool wantsFinalPass = false;
        string? reason = null;
        int criteria = 0;
        for (int i = 0; i < arguments.Count; i++)
        {
            string word = arguments[i];
            bool isNegated = word.StartsWith('!');
            int start = isNegated ? 1 : 0;
            int equals = word.IndexOf('=');
            string name = word[start..(equals < 0 ? word.Length : equals)].ToLowerInvariant();
            string? value = equals < 0 ? null : word[(equals + 1)..];
            if (name is "all" or "canonical" or "final")
            {
                if (value is not null || (name == "all" && (criteria > 1 || i < arguments.Count - 1)))
                {
                    throw ConfigurationText.Fail(
                        directive,
                        "all comes last, behind one criterion at most, and all, canonical and final take no value."
                    );
                }

                wantsFinalPass |= name == "final" && !isNegated;
                isMatch &= (name == "all" || isFinalPass) != isNegated;
                criteria++;
                continue;
            }

            criteria++;
            bool isKnown =
                name
                is "host"
                    or "originalhost"
                    or "user"
                    or "localuser"
                    or "localnetwork"
                    or "tagged"
                    or "command"
                    or "sessiontype"
                    or "version"
                    or "exec";
            if (value is null && i < arguments.Count - 1)
            {
                value = arguments[++i];
            }

            if (!isKnown)
            {
                reason ??= $"This module does not know the criterion {RemoteText.EscapeShort(name)}.";
                continue;
            }

            if (value is null || (value.Length == 0 && name is not ("tagged" or "command")))
            {
                throw ConfigurationText.Fail(directive, $"the criterion {name} of a Match needs a value.");
            }

            if (name == "exec")
            {
                reason ??= "Whether the line holds is told by a command, and this module never runs one of a configuration.";
                continue;
            }

            isMatch &= Holds(state, directive, name, value) != isNegated;
        }

        return new ConfigurationMatch(isMatch && reason is null, wantsFinalPass, isMatch ? reason : null);
    }

    // Where there is no tag or command, only an empty value matches.
    private static bool Holds(ConfigurationState state, SshDirective directive, string name, string value) =>
        name switch
        {
            "host" => ConfigurationValues.Matches(state.HostName, value, ignoreCase: true),
            "originalhost" => ConfigurationValues.Matches(state.Query.Host, value, ignoreCase: true),
            "user" => state.Matches(directive, state.UserName, value, ignoreCase: false),
            "localuser" => ConfigurationValues.Matches(state.Machine.LocalUser, value, ignoreCase: false),
            "tagged" => state.Tag.Length == 0 ? value.Length == 0 : state.Matches(directive, state.Tag, value, ignoreCase: false),
            "command" => string.IsNullOrEmpty(state.Query.Command)
                ? value.Length == 0
                : ConfigurationValues.Matches(state.Query.Command, value, ignoreCase: false),
            "sessiontype" => ConfigurationValues.Matches(SessionTypeOf(state.Query), value, ignoreCase: false),
            "version" => ConfigurationValues.Matches(state.Machine.SoftwareVersion, value, ignoreCase: false),
            _ => IsInNetworks(state, directive, value),
        };

    // The word of a file for what the connection is for. When the query does not say, it is what ssh makes of its command line.
    private static string SessionTypeOf(SshConfigurationQuery query) =>
        query.SessionType switch
        {
            SshSessionType.Shell => "shell",
            SshSessionType.Exec => "exec",
            SshSessionType.Subsystem => "subsystem",
            SshSessionType.None => "none",
            _ => string.IsNullOrEmpty(query.Command) ? "shell" : "exec",
        };

    // Whether an interface of this machine has an address in one of the networks, `10.0.0.0/8,2001:db8::/32`.
    private static bool IsInNetworks(ConfigurationState state, SshDirective directive, string networks)
    {
        bool isIn = false;
        foreach (string network in networks.Split(','))
        {
            int slash = network.IndexOf('/');
            string text = slash < 0 ? network : network[..slash];
            if (text.AsSpan().ContainsAnyExcept(AddressCharacters) || !IPAddress.TryParse(text, out IPAddress? address))
            {
                throw NoNetwork(directive, network);
            }

            byte[] start = address.GetAddressBytes();
            int length = 8 * start.Length;
            if (
                slash >= 0
                && (
                    !int.TryParse(network.AsSpan(slash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out length)
                    || length > 8 * start.Length
                )
            )
            {
                throw NoNetwork(directive, network);
            }

            // As OpenSSH, which takes an address that is not the first of its network for a mistake.
            if (!StartsAlike(start, new byte[start.Length], length, 8 * start.Length))
            {
                throw NoNetwork(directive, network);
            }

            isIn |= AddressesOf(state, directive)
                .Select(static own => own.GetAddressBytes())
                .Any(own => own.Length == start.Length && StartsAlike(own, start, 0, length));
        }

        return isIn;
    }

    private static SshConfigurationException NoNetwork(SshDirective directive, string text) =>
        ConfigurationText.Fail(directive, $"{RemoteText.EscapeShort(text)} is not a network.");

    private static IReadOnlyList<IPAddress> AddressesOf(ConfigurationState state, SshDirective directive)
    {
        try
        {
            return state.LocalAddresses;
        }
        catch (NetworkInformationException error)
        {
            throw ConfigurationText.Fail(directive, "the addresses of this machine could not be read.", error);
        }
    }

    // Whether two addresses have the same bits from one number to before another.
    private static bool StartsAlike(byte[] left, byte[] right, int from, int to)
    {
        for (int bit = from; bit < to; bit++)
        {
            if ((((left[bit / 8] ^ right[bit / 8]) >> (7 - (bit % 8))) & 1) != 0)
            {
                return false;
            }
        }

        return true;
    }
}
