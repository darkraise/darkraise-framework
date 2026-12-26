using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Win32UI.Remote;

// The values are those of Windows.
/// <summary>The parity bit that a serial port sends behind the data bits of each character.</summary>
[Experimental("DRREMOTE001")]
public enum SerialParity
{
    /// <summary>There is no parity bit.</summary>
    None = 0,

    /// <summary>The bit makes the number of ones odd.</summary>
    Odd = 1,

    /// <summary>The bit makes the number of ones even.</summary>
    Even = 2,

    /// <summary>The bit is always 1.</summary>
    Mark = 3,

    /// <summary>The bit is always 0.</summary>
    Space = 4,
}
