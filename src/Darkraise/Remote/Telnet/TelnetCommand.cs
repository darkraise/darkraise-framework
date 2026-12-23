using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Telnet;

/// <summary>What <see cref="TelnetTerminal.SendCommandAsync"/> asks of a server, beside the text it is sent (RFC 854).</summary>
/// <remarks>
/// What a server does with a command is its own choice, and the protocol has no answer to any: a server that leaves one out does
/// not say so. A break is <see cref="TelnetTerminal.SendBreakAsync"/>.
/// </remarks>
[Experimental("DRREMOTE001")]
public enum TelnetCommand
{
    /// <summary>
    /// Nothing (NOP). It is traffic for a proxy or a gateway that drops silent connections. The console of QEMU loses the key
    /// that is typed after it.
    /// </summary>
    NoOperation,

    /// <summary>Interrupt the program that is running (IP), as Ctrl+C does on most systems.</summary>
    InterruptProcess,

    /// <summary>Throw away the output that is still to come, and let the program run on (AO).</summary>
    AbortOutput,

    /// <summary>
    /// Show that you are there (AYT). A server does it with a text of its own, which arrives among the rest of the output.
    /// </summary>
    AreYouThere,

    /// <summary>Take back the last character that was typed (EC).</summary>
    EraseCharacter,

    /// <summary>Take back the line that is being typed (EL).</summary>
    EraseLine,
}
