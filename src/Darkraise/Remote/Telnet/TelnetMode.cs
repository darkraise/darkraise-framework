using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Telnet;

/// <summary>
/// What a Telnet client and its server have agreed on so far. The default value is how every session starts: the server does not
/// echo, lines are sent whole, and both directions carry text.
/// </summary>
[Experimental("DRREMOTE001")]
public readonly record struct TelnetMode
{
    /// <summary>
    /// Whether the server shows what is typed. While this is false, the application shows it. While it is true, the application
    /// never does, not even when nothing comes back, as at a password prompt.
    /// </summary>
    public bool ServerEchoes { get; init; }

    /// <summary>
    /// Whether the application sends each key as it is typed. While this is false, it lets the user edit a line and sends the
    /// line whole. It is true once the server has agreed to suppress its go-ahead signals (RFC 858).
    /// </summary>
    public bool CharacterAtATime { get; init; }

    /// <summary>
    /// Whether what this side sends arrives as it is, line ends included (RFC 856). While this is false, a carriage return goes
    /// out as <see cref="TelnetTerminalOptions.LineFeedAfterReturn"/> says.
    /// </summary>
    public bool BinaryToServer { get; init; }

    /// <summary>
    /// Whether what the server sends is read as it is (RFC 856). While this is false, the NUL that a server puts behind a lone
    /// carriage return is taken out.
    /// </summary>
    public bool BinaryToClient { get; init; }
}
