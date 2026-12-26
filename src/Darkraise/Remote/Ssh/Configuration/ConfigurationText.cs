using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Remote.Ssh.Configuration;

// What the messages about a configuration quote.
[Experimental("DRREMOTE001")]
internal static class ConfigurationText
{
    public static string Show(string path) => RemoteText.EscapePath(path);

    public static string At(string file, int line) => string.Create(CultureInfo.InvariantCulture, $"{Show(file)} line {line}");

    // A failure that a line is to blame for.
    public static SshConfigurationException Fail(string file, int line, string what, Exception? innerException = null) =>
        new($"{At(file, line)}: {what}", [], innerException);

    public static SshConfigurationException Fail(SshDirective directive, string what, Exception? innerException = null) =>
        Fail(directive.File, directive.Line, what, innerException);
}
