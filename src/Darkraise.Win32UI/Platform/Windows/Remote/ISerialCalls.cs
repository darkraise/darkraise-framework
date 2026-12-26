using System.Diagnostics.CodeAnalysis;
using Microsoft.Win32.SafeHandles;
using static Darkraise.Win32UI.Core.NativeMethods;

namespace Darkraise.Win32UI.Remote;

/// <summary>The calls of Windows that only a serial port answers, so that a test can answer them in its place.</summary>
/// <remarks>Each member is the function of its name, and returns Windows' error, which is 0 when the call worked.</remarks>
[Experimental("DRREMOTE001")]
internal interface ISerialCalls
{
    /// <summary><c>CreateFileW</c>, whose handle the caller owns. It is invalid when the call failed.</summary>
    int Open(string path, uint access, uint shareMode, uint disposition, uint flags, out SafeFileHandle handle);

    int SetupComm(SafeFileHandle handle, uint receiveQueue, uint sendQueue);

    int GetCommState(SafeFileHandle handle, ref DCB settings);

    int SetCommState(SafeFileHandle handle, in DCB settings);

    int SetCommTimeouts(SafeFileHandle handle, in COMMTIMEOUTS timeouts);

    /// <param name="handle">The port.</param>
    /// <param name="lineErrors">The line errors since the last call, a set of <c>CE_</c> flags.</param>
    int ClearCommError(SafeFileHandle handle, out uint lineErrors);

    int SetCommBreak(SafeFileHandle handle);

    int ClearCommBreak(SafeFileHandle handle);

    /// <param name="handle">The port.</param>
    /// <param name="function"><c>SETRTS</c> or one of the three beside it.</param>
    int EscapeCommFunction(SafeFileHandle handle, uint function);
}
