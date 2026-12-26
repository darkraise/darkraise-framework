using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    // Serial ports - kernel32.dll

    /// <summary>Asks the driver for queues of these lengths in bytes; an odd length is refused with error 13.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetupComm(SafeFileHandle hFile, uint dwInQueue, uint dwOutQueue);

    /// <summary>Reads the port's settings; <see cref="DCB.DCBlength"/> is set by the caller.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCommState(SafeFileHandle hFile, ref DCB lpDCB);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetCommState(SafeFileHandle hFile, in DCB lpDCB);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetCommTimeouts(SafeFileHandle hFile, in COMMTIMEOUTS lpCommTimeouts);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetCommBreak(SafeFileHandle hFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ClearCommBreak(SafeFileHandle hFile);

    /// <summary>
    /// Raises or drops a control line: <paramref name="dwFunc"/> is <see cref="SETRTS"/> or one of the three beside it.
    /// </summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EscapeCommFunction(SafeFileHandle hFile, uint dwFunc);

    /// <summary>
    /// Reads and clears the line errors since the last call, a set of <c>CE_</c> flags. <paramref name="lpStat"/> points to a
    /// <c>COMSTAT</c>, or is 0 for a caller that does not want one.
    /// </summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ClearCommError(SafeFileHandle hFile, out uint lpErrors, nint lpStat);

    // EscapeCommFunction functions
    internal const uint SETRTS = 3;
    internal const uint CLRRTS = 4;
    internal const uint SETDTR = 5;
    internal const uint CLRDTR = 6;

    // ClearCommError: received bytes were lost, in the driver's queue or in the hardware
    internal const uint CE_RXOVER = 0x0001;
    internal const uint CE_OVERRUN = 0x0002;

    /// <summary>The settings of a serial port.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct DCB
    {
        /// <summary>The size of this struct, 28.</summary>
        public uint DCBlength;

        public uint BaudRate;

        /// <summary>
        /// The bit fields of winbase.h, from bit 0 on: <c>fBinary</c>, <c>fParity</c>, <c>fOutxCtsFlow</c>, <c>fOutxDsrFlow</c>,
        /// <c>fDtrControl</c> (2 bits), <c>fDsrSensitivity</c>, <c>fTXContinueOnXoff</c>, <c>fOutX</c>, <c>fInX</c>,
        /// <c>fErrorChar</c>, <c>fNull</c>, <c>fRtsControl</c> (2 bits), <c>fAbortOnError</c>; 17 reserved bits follow.
        /// </summary>
        public uint Flags;

        public ushort wReserved;
        public ushort XonLim;
        public ushort XoffLim;
        public byte ByteSize;
        public byte Parity;
        public byte StopBits;
        public byte XonChar;
        public byte XoffChar;
        public byte ErrorChar;
        public byte EofChar;
        public byte EvtChar;
        public ushort wReserved1;
    }

    /// <summary>The time-outs of a serial port in milliseconds, which hold for every read and write on it.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct COMMTIMEOUTS
    {
        public uint ReadIntervalTimeout;
        public uint ReadTotalTimeoutMultiplier;
        public uint ReadTotalTimeoutConstant;
        public uint WriteTotalTimeoutMultiplier;
        public uint WriteTotalTimeoutConstant;
    }
}
