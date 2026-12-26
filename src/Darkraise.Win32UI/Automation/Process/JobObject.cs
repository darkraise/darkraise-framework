using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Darkraise.Win32UI.Core;
using SysProcess = global::System.Diagnostics.Process;

namespace Darkraise.Win32UI.Automation.Process;

/// <summary>
/// A Windows job object that kills every process in it when it is disposed. The handle also closes when the owning
/// process dies, so assigned processes never outlive their owner, even after a crash.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class JobObject : IDisposable
{
    // Held across each native call so Dispose cannot close the handle, and Windows reuse its value, mid-call.
    readonly Lock _lock = new();
    readonly uint _breakaway;
    nint _handle;

    /// <summary>Creates an anonymous job that kills its processes when it closes.</summary>
    /// <exception cref="Win32Exception">The job could not be created or configured.</exception>
    public JobObject()
        : this(allowBreakaway: false) { }

    /// <summary>Creates an anonymous job that kills its processes when it closes.</summary>
    /// <param name="allowBreakaway">
    /// Whether a process in the job may start a child outside it by passing <c>CREATE_BREAKAWAY_FROM_JOB</c>. Such a
    /// child survives the job's close and <see cref="Terminate"/>; every other child joins the job.
    /// </param>
    /// <exception cref="Win32Exception">The job could not be created or configured.</exception>
    public JobObject(bool allowBreakaway)
    {
        var handle = NativeMethods.CreateJobObjectW(0, null);
        if (handle == 0)
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "CreateJobObject failed.");

        _breakaway = allowBreakaway ? NativeMethods.JOB_OBJECT_LIMIT_BREAKAWAY_OK : 0u;
        try
        {
            SetLimits(handle, NativeMethods.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | _breakaway);
        }
        catch
        {
            NativeMethods.CloseHandle(handle);
            throw;
        }

        _handle = handle;
    }

    static void SetLimits(nint handle, uint flags)
    {
        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.BasicLimitInformation.LimitFlags = flags;
        if (
            !NativeMethods.SetInformationJobObject(
                handle,
                NativeMethods.JobObjectExtendedLimitInformation,
                ref info,
                (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()
            )
        )
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "SetInformationJobObject failed.");
    }

    /// <summary>Adds a running process to the job.</summary>
    /// <exception cref="Win32Exception">Windows refused, for example because the process has exited.</exception>
    public void Assign(SysProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);
        var processHandle = process.Handle;
        lock (_lock)
        {
            if (!NativeMethods.AssignProcessToJobObject(Handle, processHandle))
                throw new Win32Exception(Marshal.GetLastPInvokeError(), $"Process {process.Id} could not be added to the job.");
        }
    }

    /// <summary>Whether a process is in this job.</summary>
    /// <exception cref="Win32Exception">Windows could not tell, for example because the process handle is invalid.</exception>
    public bool Contains(SysProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);
        var processHandle = process.Handle;
        lock (_lock)
        {
            if (!NativeMethods.IsProcessInJob(processHandle, Handle, out var inJob))
                throw new Win32Exception(Marshal.GetLastPInvokeError(), $"Job membership of process {process.Id} is unknown.");
            return inJob;
        }
    }

    /// <summary>
    /// Ends every process still in the job, each with <paramref name="exitCode"/>. The job stays open: later
    /// processes can still be assigned, and closing it still kills them.
    /// </summary>
    /// <exception cref="Win32Exception">Windows refused.</exception>
    public void Terminate(uint exitCode)
    {
        lock (_lock)
        {
            if (!NativeMethods.TerminateJobObject(Handle, exitCode))
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "TerminateJobObject failed.");
        }
    }

    /// <summary>Lets the processes in the job, and what they start, run on after it closes.</summary>
    /// <exception cref="Win32Exception">Windows refused.</exception>
    internal void LetRunOn()
    {
        lock (_lock)
        {
            SetLimits(Handle, _breakaway);
        }
    }

    /// <summary>The job's limit flags as Windows reports them.</summary>
    internal uint QueryLimitFlagsForTest()
    {
        lock (_lock)
        {
            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            if (
                !NativeMethods.QueryInformationJobObject(
                    Handle,
                    NativeMethods.JobObjectExtendedLimitInformation,
                    ref info,
                    (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>(),
                    out _
                )
            )
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "QueryInformationJobObject failed.");
            return info.BasicLimitInformation.LimitFlags;
        }
    }

    /// <summary>Closes the job, which kills every process still in it.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            if (_handle == 0)
                return;
            NativeMethods.CloseHandle(_handle);
            _handle = 0;
        }
    }

    /// <summary>For starting a process in the job; the caller keeps the job open meanwhile.</summary>
    internal nint Handle => _handle != 0 ? _handle : throw new ObjectDisposedException(nameof(JobObject));
}
