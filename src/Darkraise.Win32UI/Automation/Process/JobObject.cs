using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Darkraise.Win32UI.Automation.Interop;
using SysProcess = global::System.Diagnostics.Process;

namespace Darkraise.Win32UI.Automation.Process;

/// <summary>
/// A Windows job object that kills every process in it when it is disposed. The handle also closes when the owning
/// process dies, so assigned processes never outlive their owner, even after a crash.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class JobObject : IDisposable
{
    nint _handle;

    /// <exception cref="Win32Exception">The job could not be created or configured.</exception>
    public JobObject()
    {
        var handle = NativeMethods.CreateJobObjectW(0, null);
        if (handle == 0)
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "CreateJobObject failed.");

        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.BasicLimitInformation.LimitFlags = NativeMethods.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        if (
            !NativeMethods.SetInformationJobObject(
                handle,
                NativeMethods.JobObjectExtendedLimitInformation,
                ref info,
                (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()
            )
        )
        {
            var error = Marshal.GetLastPInvokeError();
            NativeMethods.CloseHandle(handle);
            throw new Win32Exception(error, "SetInformationJobObject failed.");
        }

        _handle = handle;
    }

    /// <summary>Adds a running process to the job.</summary>
    /// <exception cref="Win32Exception">Windows refused, for example because the process has exited.</exception>
    public void Assign(SysProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);
        if (!NativeMethods.AssignProcessToJobObject(Handle, process.Handle))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), $"Process {process.Id} could not be added to the job.");
    }

    public bool Contains(SysProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);
        if (!NativeMethods.IsProcessInJob(process.Handle, Handle, out var inJob))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), $"Job membership of process {process.Id} is unknown.");
        return inJob;
    }

    /// <summary>Closes the job, which kills every process still in it.</summary>
    public void Dispose()
    {
        var handle = Interlocked.Exchange(ref _handle, 0);
        if (handle != 0)
            NativeMethods.CloseHandle(handle);
    }

    nint Handle => _handle != 0 ? _handle : throw new ObjectDisposedException(nameof(JobObject));
}
