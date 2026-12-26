using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Remote.Ssh.Configuration;

// Puts values in the place of the tokens (`%h`), the variables (`${NAME}`) and the `~` of an option's arguments, each option with
// those that OpenSSH's manual gives it. What a value holds is not looked at again. The tokens stand for what is in effect when
// they are replaced: at the end of the evaluation for all but Hostname and Include.
[Experimental("DRREMOTE001")]
internal sealed class ConfigurationTokens(ConfigurationState state)
{
    private const string OfHostname = "h";
    private const string OfProxyJump = "hnpr";
    private const string OfUser = "dhijkLlnpu";
    private const string OfAll = "CdhijkLlnpru";

    // Those of the paths of an Include.
    private const string Wildcards = "*?[";

    // How many characters the values of one evaluation have come to. A line of `%r%r%r` makes of a file many times its length.
    private long _length;

    // Whether the user is being put together, which a %r in the ProxyJump behind the %j of a User asks for once more.
    private bool _isReadingUser;

    // The ProxyJump that was taken apart last, and its last host as the file has it. Every %j asks for it.
    private SshDirective? _jump;
    private string _jumpHost = "";

    private ConfigurationMachine Machine => state.Machine;

    // The arguments of a line with everything in them replaced. False, and why, when something in them stands for nothing.
    public bool TryReplace(
        SshDirective directive,
        [NotNullWhen(true)] out IReadOnlyList<string>? arguments,
        [NotNullWhen(false)] out string? reason
    )
    {
        reason = null;
        List<string> replaced = [];
        foreach (string argument in directive.Arguments)
        {
            string? value = directive.Keyword switch
            {
                "Hostname" => Replace(directive, argument, OfHostname, takesVariables: false, out reason),
                "User" => ReadUser(out reason),
                "ProxyJump" => ReplaceJump(directive, argument, out reason),
                "IdentityFile" or "CertificateFile" or "IdentityAgent" or "ForwardAgent" or "UserKnownHostsFile" => ReplacePath(
                    directive,
                    argument,
                    out reason
                ),
                "GlobalKnownHostsFile" => ReplaceHome(argument, out string rest, out reason) is { } home ? home + rest : null,
                "RemoteCommand" => Replace(directive, argument, OfAll, takesVariables: false, out reason),
                "SetEnv" => ReplaceVariable(directive, argument, out reason),
                "LocalForward" or "RemoteForward" or "DynamicForward" => ReplaceForward(directive, argument, out reason),
                _ => argument,
            };
            if (string.IsNullOrEmpty(value))
            {
                arguments = null;
                reason ??= "nothing is left of it.";
                return false;
            }

            replaced.Add(value);
        }

        arguments = replaced;
        reason = null;
        return true;
    }

    // An argument of an Include, or null and why. Null without a reason when it starts with a `~` that its file may not have.
    // Here the `~` comes behind the tokens and the variables, one of which may hold it, as with ssh.
    public string? ReplaceInclude(SshDirective directive, string argument, bool takesHome, out string? reason)
    {
        if (Replace(directive, argument, OfAll, takesVariables: true, out reason) is not { } path)
        {
            return null;
        }

        if (!takesHome && path.StartsWith('~'))
        {
            return null;
        }

        return ReplaceHome(path, out string rest, out reason) is { } home ? home + rest : null;
    }

    // The user to log in as, or null and why, but for one of whom nothing is left.
    public string? ReadUser(out string? reason)
    {
        reason = null;
        if (state.Query.UserName is { } asked)
        {
            return asked;
        }

        if (state.Find("User") is not { } directive)
        {
            return Machine.LocalUser;
        }

        if (_isReadingUser)
        {
            reason = "the user and the jump host need each other.";
            return null;
        }

        _isReadingUser = true;
        try
        {
            string? user = Replace(directive, directive.Arguments[0], OfUser, takesVariables: true, out reason);
            return user is "" ? null : user;
        }
        finally
        {
            _isReadingUser = false;
        }
    }

    // The hops of a ProxyJump are taken apart first, or a value with a comma or an `@` in it would name other hosts. The answer
    // has the plain form of each, whichever the file had.
    private string? ReplaceJump(SshDirective directive, string argument, out string? reason)
    {
        reason = null;
        if (ConfigurationValues.IsWord(argument, "none"))
        {
            return argument;
        }

        List<(string? User, string Host, int? Port)> hops = [];
        var text = new StringBuilder();
        foreach ((string? User, string Host, int? Port) hop in ConfigurationValues.ReadJump(argument) ?? [])
        {
            string? host = Replace(directive, hop.Host, OfProxyJump, takesVariables: false, out reason);
            string? user =
                reason is null && hop.User is not null
                    ? Replace(directive, hop.User, OfProxyJump, takesVariables: false, out reason)
                    : null;
            if (host is null || reason is not null)
            {
                return null;
            }

            hops.Add((user, host, hop.Port));
            text.Append(text.Length == 0 ? "" : ",");
            text.Append(user is null ? "" : $"{user}@");
            text.Append(host.Contains(':') ? $"[{host}]" : host);
            text.Append(hop.Port is { } port ? string.Create(CultureInfo.InvariantCulture, $":{port}") : "");
        }

        string jump = text.ToString();
        if (ConfigurationValues.ReadJump(jump) is not { } read || !read.SequenceEqual(hops))
        {
            throw ConfigurationText.Fail(directive, "the value of a token makes other hosts of this ProxyJump.");
        }

        return jump;
    }

    // The last host of the ProxyJump in effect, empty without one.
    private string? ReadJumpHost(out string? reason)
    {
        reason = null;
        if (state.Find("ProxyJump") is not { } directive || ConfigurationValues.IsWord(directive.Arguments[0], "none"))
        {
            return "";
        }

        if (!ReferenceEquals(directive, _jump))
        {
            _jump = directive;
            _jumpHost = ConfigurationValues.ReadJump(directive.Arguments[0]) is { } hops ? hops[hops.Count - 1].Host : "";
        }

        return Replace(directive, _jumpHost, OfProxyJump, takesVariables: false, out reason);
    }

    private string? ReplacePath(SshDirective directive, string argument, out string? reason) =>
        ReplaceHome(argument, out string rest, out reason) is { } home
        && Replace(directive, rest, OfAll, takesVariables: true, out reason) is { } path
            ? home + path
            : null;

    // What a `~` at the start stands for, empty without one, and what is left behind it. Null when it names another user, whose
    // home directory .NET cannot tell.
    private string? ReplaceHome(string argument, out string rest, out string? reason)
    {
        rest = argument;
        reason = null;
        if (!argument.StartsWith('~'))
        {
            return "";
        }

        rest = argument[1..];
        if (rest.Length > 0 && !Machine.IsSeparator(rest[0]))
        {
            reason = "it names the home directory of another user.";
            return null;
        }

        if (Machine.Home is null)
        {
            reason = "the user has no home directory.";
            return null;
        }

        return rest.Length == 0 ? Machine.Home : Machine.Home.TrimEnd('/');
    }

    // The tokens stand in the value alone.
    private string? ReplaceVariable(SshDirective directive, string argument, out string? reason)
    {
        int equals = argument.IndexOf('=') + 1;
        return Replace(directive, argument[equals..], OfAll, takesVariables: true, out reason) is { } value
            ? argument[..equals] + value
            : null;
    }

    // Whether an end of a forward is a port or a path is told once its variables are replaced, because one may hold the path. The
    // tokens stand in a path alone.
    private string? ReplaceForward(SshDirective directive, string argument, out string? reason)
    {
        string? end = Replace(directive, argument, allowed: null, takesVariables: true, out reason);
        return end is not null && end.Contains('/') ? Replace(directive, argument, OfAll, takesVariables: true, out reason) : end;
    }

    // Null for `allowed` leaves a `%` as it is.
    private string? Replace(SshDirective directive, string text, string? allowed, bool takesVariables, out string? reason)
    {
        reason = null;
        var replaced = new StringBuilder();
        ReadOnlySpan<char> rest = text;
        while (!rest.IsEmpty)
        {
            int next = rest.IndexOfAny('%', '$');
            Append(directive, replaced, next < 0 ? rest : rest[..next]);
            if (next < 0)
            {
                break;
            }

            rest = rest[next..];
            string? value;
            int length;
            if (rest[0] == '%' && allowed is not null)
            {
                length = Math.Min(2, rest.Length);
                bool isInclude = directive.Keyword == "Include";
                value = ReadToken(rest[..length], allowed, isInclude, out reason);
                if (isInclude && rest is not ['%', 'd', ..] && value.AsSpan().ContainsAny(Wildcards))
                {
                    // The host or the user would pick the files by a pattern of its own.
                    value = null;
                    reason = $"what {rest[..length]} stands for holds a wildcard.";
                }
            }
            else if (takesVariables && rest is ['$', '{', ..])
            {
                int end = rest.IndexOf('}');
                length = end + 1;
                value = end < 0 ? null : Machine.Variable(rest[2..end].ToString());
                reason = value is null ? $"{RemoteText.EscapeShort(rest[..Math.Max(length, 2)].ToString())} is not set." : null;
            }
            else
            {
                length = 1;
                value = rest[..1].ToString();
            }

            if (value is null)
            {
                return null;
            }

            Append(directive, replaced, value);
            rest = rest[length..];
        }

        return replaced.ToString();
    }

    private void Append(SshDirective directive, StringBuilder replaced, ReadOnlySpan<char> value)
    {
        _length += value.Length;
        if (replaced.Length + value.Length > state.Limits.MaxConfigurationLineLength)
        {
            throw Exceeds(directive, nameof(RemoteLimits.MaxConfigurationLineLength), state.Limits.MaxConfigurationLineLength);
        }

        if (_length > state.Limits.MaxConfigurationLength)
        {
            throw Exceeds(directive, nameof(RemoteLimits.MaxConfigurationLength), state.Limits.MaxConfigurationLength);
        }

        replaced.Append(value);
    }

    private static SshConfigurationException Exceeds(SshDirective directive, string limit, int value) =>
        ConfigurationText.Fail(
            directive,
            string.Create(CultureInfo.InvariantCulture, $"{limit} is {value}; what its tokens stand for is longer.")
        );

    // The value of a `%` and the character behind it. In an Include ssh takes the alias of the host's key as it is written, and
    // the host in effect without one.
    private string? ReadToken(ReadOnlySpan<char> token, string allowed, bool isInclude, out string? reason)
    {
        reason = null;
        if (token is ['%', '%'])
        {
            return "%";
        }

        string? value = null;
        if (token.Length == 2 && allowed.Contains(token[1]))
        {
            value = token[1] switch
            {
                'h' => state.HostName,
                'n' => state.Query.Host,
                'p' => state.Port.ToString(CultureInfo.InvariantCulture),
                'r' => ReadUser(out reason),
                'j' => ReadJumpHost(out reason),
                'k' when isInclude => state.Read("HostKeyAlias") ?? state.HostName,
                'k' => state.HostKey,
                'd' => Machine.Home,
                'u' => Machine.LocalUser,
                'i' => Machine.UserId,
                'l' => Machine.LocalHost,
                'L' => Machine.LocalHost.Split('.')[0],
                _ => HashConnection(out reason),
            };
        }

        if (value is null)
        {
            reason ??= $"{RemoteText.EscapeShort(token.ToString())} stands for nothing here.";
        }

        return value;
    }

    // %C, by which OpenSSH names what belongs to one connection: this machine, the host, the port, the user and the jump host.
    private string? HashConnection(out string? reason)
    {
        string? user = ReadUser(out reason);
        string? jump = reason is null ? ReadJumpHost(out reason) : null;
        if (user is null || jump is null)
        {
            return null;
        }

        string port = state.Port.ToString(CultureInfo.InvariantCulture);
        byte[] connection = Encoding.UTF8.GetBytes(Machine.LocalHost + state.HostName + port + user + jump);
#pragma warning disable CA5350 // the manual defines the token as this hash, and a name of a file is all it is for
        return Convert.ToHexStringLower(SHA1.HashData(connection));
#pragma warning restore CA5350
    }
}
