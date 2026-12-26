using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Telnet;

/// <summary>The mode that a Telnet session has now.</summary>
/// <remarks>An application can make the arguments itself, to test its own handler.</remarks>
[Experimental("DRREMOTE001")]
public sealed class TelnetModeEventArgs : EventArgs
{
    /// <summary>Creates the arguments.</summary>
    /// <param name="mode">The new mode.</param>
    public TelnetModeEventArgs(TelnetMode mode) => Mode = mode;

    /// <summary>What the client and the server have agreed on.</summary>
    public TelnetMode Mode { get; }
}
