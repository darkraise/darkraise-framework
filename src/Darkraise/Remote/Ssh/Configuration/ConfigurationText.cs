using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Remote.Ssh.Configuration;

// What the messages about a configuration quote.
[Experimental("DRREMOTE001")]
internal static class ConfigurationText
{
    // A path as it is, for the backslashes of one of Windows would double, unless it holds a character that must not be shown.
    public static string Show(string path) =>
        path.Any(static c => c != '\\' && RemoteText.IsEscaped(c)) ? RemoteText.Escape(path, maxLength: 1_024) : path;

    public static string At(string file, int line) => string.Create(CultureInfo.InvariantCulture, $"{Show(file)} line {line}");

    // A failure that a line is to blame for.
    public static SshConfigurationException Fail(string file, int line, string what, Exception? innerException = null) =>
        new($"{At(file, line)}: {what}", [], innerException);

    public static SshConfigurationException Fail(SshDirective directive, string what, Exception? innerException = null) =>
        Fail(directive.File, directive.Line, what, innerException);
}
