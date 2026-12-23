using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh;

/// <summary>The terminal that the server makes for a shell or a command.</summary>
[Experimental("DRREMOTE001")]
public sealed class SshTerminalOptions
{
    private static readonly ReadOnlyDictionary<SshTerminalMode, uint> DefaultModes = new(
        new Dictionary<SshTerminalMode, uint> { [SshTerminalMode.Iutf8] = 1 }
    );

    /// <summary>
    /// The kind of terminal the application shows, as the server puts it into the variable <c>TERM</c>. The default is
    /// <c>xterm-256color</c>.
    /// </summary>
    public string TerminalType { get; set; } = "xterm-256color";

    /// <summary>
    /// The size of the terminal. The default is 80 columns and 24 rows. No number in it is negative, and the server ignores one
    /// that is 0.
    /// </summary>
    public TerminalSize Size { get; set; } = new(80, 24);

    /// <summary>
    /// The settings the terminal starts with. Those that are not named here are the server's to choose. The default is
    /// <see cref="SshTerminalMode.Iutf8"/> alone, set to 1.
    /// </summary>
    public IReadOnlyDictionary<SshTerminalMode, uint> Modes { get; set; } = DefaultModes;
}
