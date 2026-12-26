using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Remote.Ssh.Configuration;

// Refuses the lines with a value that the evaluation reads itself and cannot read. The values of the other options are for
// whoever applies them.
[Experimental("DRREMOTE001")]
internal static class ConfigurationCheck
{
    private const int MaxDomainLength = 255;

    public static void Check(SshDirective directive)
    {
        IReadOnlyList<string> arguments = directive.Arguments;
        bool isWellFormed = directive.Keyword switch
        {
            "Port" => ConfigurationValues.TryReadPort(arguments[0], out int port) && port > 0,
            "ProxyJump" => IsNone(arguments[0]) || ConfigurationValues.ReadJump(arguments[0]) is not null,
            "CanonicalizeHostname" => ConfigurationValues.IsWord(arguments[0], "always")
                || ConfigurationValues.TryReadFlag(arguments[0], out _),
            "CanonicalizeFallbackLocal" => ConfigurationValues.TryReadFlag(arguments[0], out _),
            "CanonicalizeMaxDots" => TryReadCount(arguments[0], out _),
            "CanonicalDomains" => IsNoneAlone(arguments) && arguments.All(static one => IsNone(one) || IsDomain(one)),
            "CanonicalizePermittedCNAMEs" => IsNoneAlone(arguments) && arguments.All(static one => IsNone(one) || IsPair(one)),
            "UserKnownHostsFile" or "GlobalKnownHostsFile" => IsNoneAlone(arguments),
            "SetEnv" => arguments.All(static one => one.IndexOf('=') > 0),
            "SendEnv" => arguments.All(static one => !one.Contains('=')),
            _ => true,
        };
        if (!isWellFormed)
        {
            // The value of a variable may be a secret.
            throw ConfigurationText.Fail(
                directive,
                directive.Keyword switch
                {
                    "SetEnv" => "SetEnv has an argument that is not a name, a = and a value.",
                    "SendEnv" => $"SendEnv takes names alone, and {NameWithValue(arguments)} has a = and a value.",
                    _ => $"{RemoteText.EscapeShort(string.Join(' ', arguments))} is not a value of {directive.Keyword}.",
                }
            );
        }
    }

    public static bool IsNone(string argument) => ConfigurationValues.IsWord(argument, "none");

    // The count of CanonicalizeMaxDots.
    public static bool TryReadCount(string text, out int count) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out count);

    // Whether a text can be the name of a domain. The name of a host goes into paths, so an alias that DNS answers with is held
    // to this too. A final dot is allowed. DNS has no name of more than 255 characters.
    public static bool IsDomain(string name)
    {
        char last = '.';
        foreach (char c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_' && (last == '.' || c is not ('.' or '-')))
            {
                return false;
            }

            last = c;
        }

        return name.Length is > 0 and <= MaxDomainLength;
    }

    // Whether a name that the evaluation puts together can be the host of a connection.
    public static bool IsHost(string name)
    {
        try
        {
            _ = new RemoteEndpoint(name, 1);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // The first name that a value stands behind, for a message.
    private static string NameWithValue(IReadOnlyList<string> arguments)
    {
        string argument = arguments.First(static one => one.Contains('='));
        string name = argument[..argument.IndexOf('=')];
        return name.Length > 0 ? RemoteText.EscapeShort(name) : "one of them";
    }

    private static bool IsNoneAlone(IReadOnlyList<string> arguments) => arguments.Count == 1 || !arguments.Any(IsNone);

    // `*`, or a list of patterns, a colon and another list.
    private static bool IsPair(string text)
    {
        int colon = text.IndexOf(':');
        return text == "*" || (colon >= 0 && colon < text.Length - 1);
    }
}
