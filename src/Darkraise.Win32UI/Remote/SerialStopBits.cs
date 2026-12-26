using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Win32UI.Remote;

// The values are those of Windows.
/// <summary>How long a serial port rests behind each character.</summary>
[Experimental("DRREMOTE001")]
public enum SerialStopBits
{
    /// <summary>For the time of one bit.</summary>
    One = 0,

    /// <summary>For the time of one and a half bits. Most devices take it with 5 data bits alone.</summary>
    OnePointFive = 1,

    /// <summary>For the time of two bits. Most devices do not take it with 5 data bits.</summary>
    Two = 2,
}
