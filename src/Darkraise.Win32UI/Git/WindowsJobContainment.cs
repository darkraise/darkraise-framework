using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Git.Execution;

namespace Darkraise.Win32UI.Git;

public sealed class WindowsJobContainment : IGitProcessContainment
{
    public IGitProcessScope Contain(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);

        var job = new JobObject();
        try
        {
            job.Assign(process);
        }
        catch (Win32Exception) when (process.HasExited)
        {
            // A command that already finished has nothing left to contain.
        }
        catch
        {
            job.Dispose();
            throw;
        }

        return job;
    }
}

// Closing the last handle kills every process still in the job, so a crashed host cannot leak git children.
internal sealed partial class JobObject : IGitProcessScope
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;

    // An abandoned stdin copy can call Terminate while DisposeAsync disposes the scope; a closed handle value can be
    // reused by another job.
    private readonly object _gate = new();
    private nint _handle;

    public JobObject()
    {
        _handle = CreateJobObjectW(0, null);
        if (_handle == 0)
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        var info = new ExtendedLimitInformation
        {
            BasicLimitInformation = new BasicLimitInformation { LimitFlags = JobObjectLimitKillOnJobClose },
        };
        if (
            !SetInformationJobObject(
                _handle,
                JobObjectExtendedLimitInformation,
                ref info,
                (uint)Unsafe.SizeOf<ExtendedLimitInformation>()
            )
        )
        {
            var error = Marshal.GetLastPInvokeError();
            _ = CloseHandle(_handle);
            _handle = 0;
            throw new Win32Exception(error);
        }
    }

    public void Assign(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        ObjectDisposedException.ThrowIf(_handle == 0, this);

        if (!AssignProcessToJobObject(_handle, process.Handle))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    public void Terminate()
    {
        lock (_gate)
        {
            if (_handle != 0)
                _ = TerminateJobObject(_handle, 1);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_handle == 0)
                return;
            _ = CloseHandle(_handle);
            _handle = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimitInformation
    {
        public BasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateJobObjectW(nint jobAttributes, string? name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(nint job, int infoClass, ref ExtendedLimitInformation info, uint length);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(nint job, nint process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateJobObject(nint job, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
