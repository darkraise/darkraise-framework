using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;
using Microsoft.Win32.SafeHandles;
using static Darkraise.Win32UI.Core.NativeMethods;

namespace Darkraise.Win32UI.Remote;

/// <summary>Windows itself. No test sees these calls work, for that takes a port, so there is no logic here.</summary>
[Experimental("DRREMOTE001")]
internal sealed class SerialCalls : ISerialCalls
{
    public static readonly SerialCalls Windows = new();

    // Windows' error for a device that does not work.
    private const int GeneralFailure = 31;

    private SerialCalls() { }

    public int Open(string path, uint access, uint shareMode, uint disposition, uint flags, out SafeFileHandle handle)
    {
        nint opened = CreateFileW(path, access, shareMode, 0, disposition, flags, 0);
        int error = ErrorOf(opened != INVALID_HANDLE_VALUE);
        handle = new SafeFileHandle(opened, ownsHandle: true);
        return error;
    }

    public int SetupComm(SafeFileHandle handle, uint receiveQueue, uint sendQueue) =>
        ErrorOf(NativeMethods.SetupComm(handle, receiveQueue, sendQueue));

    public int GetCommState(SafeFileHandle handle, ref DCB settings) => ErrorOf(NativeMethods.GetCommState(handle, ref settings));

    public int SetCommState(SafeFileHandle handle, in DCB settings) => ErrorOf(NativeMethods.SetCommState(handle, in settings));

    public int SetCommTimeouts(SafeFileHandle handle, in COMMTIMEOUTS timeouts) =>
        ErrorOf(NativeMethods.SetCommTimeouts(handle, in timeouts));

    public int ClearCommError(SafeFileHandle handle, out uint lineErrors) =>
        ErrorOf(NativeMethods.ClearCommError(handle, out lineErrors, 0));

    public int SetCommBreak(SafeFileHandle handle) => ErrorOf(NativeMethods.SetCommBreak(handle));

    public int ClearCommBreak(SafeFileHandle handle) => ErrorOf(NativeMethods.ClearCommBreak(handle));

    public int EscapeCommFunction(SafeFileHandle handle, uint function) =>
        ErrorOf(NativeMethods.EscapeCommFunction(handle, function));

    // It reads the error of the call that its argument is, before anything else can replace it. A driver that fails and names no
    // error must not pass for one that worked.
    private static int ErrorOf(bool succeeded) =>
        succeeded ? 0
        : Marshal.GetLastPInvokeError() is not 0 and var error ? error
        : GeneralFailure;
}
