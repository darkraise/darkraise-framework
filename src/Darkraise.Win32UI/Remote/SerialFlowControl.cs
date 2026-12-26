using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Win32UI.Remote;

/// <summary>How each end of a serial line tells the other one to pause.</summary>
[Experimental("DRREMOTE001")]
public enum SerialFlowControl
{
    /// <summary>Not at all. What comes in while no program can take it is lost.</summary>
    None = 0,

    /// <summary>By the lines RTS and CTS.</summary>
    RtsCts = 1,

    /// <summary>By the characters XON (0x11) and XOFF (0x13), which the data itself then cannot hold.</summary>
    XonXoff = 2,

    /// <summary>By the lines DTR and DSR.</summary>
    DsrDtr = 3,
}
