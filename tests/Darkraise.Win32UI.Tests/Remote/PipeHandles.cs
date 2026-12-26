using System.ComponentModel;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Win32UI.Tests.Remote;

/// <summary>
/// The two ends of a pipe, made for overlapped calls: handles that a serial device can hold in the place of a port.
/// </summary>
internal static class PipeHandles
{
    private const uint BufferSize = 4096;

    public static (SafeFileHandle Far, SafeFileHandle Port) Open()
    {
        string name = $@"\\.\pipe\darkraise-serial-test-{Guid.NewGuid():N}";
        nint far = NativeMethods.CreateNamedPipeW(
            name,
            NativeMethods.PIPE_ACCESS_INBOUND
                | NativeMethods.PIPE_ACCESS_OUTBOUND
                | NativeMethods.FILE_FLAG_OVERLAPPED
                | NativeMethods.FILE_FLAG_FIRST_PIPE_INSTANCE,
            NativeMethods.PIPE_REJECT_REMOTE_CLIENTS,
            1,
            BufferSize,
            BufferSize,
            0,
            0
        );
        int error = Marshal.GetLastPInvokeError();
        if (far == NativeMethods.INVALID_HANDLE_VALUE)
        {
            throw new Win32Exception(error);
        }

        var farEnd = new SafeFileHandle(far, ownsHandle: true);
        nint port = NativeMethods.CreateFileW(
            name,
            NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE,
            0,
            0,
            NativeMethods.OPEN_EXISTING,
            NativeMethods.FILE_FLAG_OVERLAPPED,
            0
        );
        error = Marshal.GetLastPInvokeError();
        if (port == NativeMethods.INVALID_HANDLE_VALUE)
        {
            farEnd.Dispose();
            throw new Win32Exception(error);
        }

        return (farEnd, new SafeFileHandle(port, ownsHandle: true));
    }
}
