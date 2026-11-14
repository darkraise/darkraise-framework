using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Git.Execution;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Git;

public sealed class WindowsJobContainment : IGitProcessContainment, IGitProcessLauncher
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

    // Starts git already inside a new job, so nothing git starts can run outside it. Null when .NET's process-start
    // lock was not found: without it a concurrent Process.Start could inherit git's pipe ends.
    public GitLaunchedProcess? Launch(ProcessStartInfo startInfo)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        if (WindowsProcessLauncher.ProcessStartLock.Value is not { } startLock)
            return null;

        var job = new JobObject();
        try
        {
            var (process, input, output, error) = WindowsProcessLauncher.Launch(startInfo, job.Handle, startLock);
            return new GitLaunchedProcess(process, job, input, output, error);
        }
        catch
        {
            job.Dispose();
            throw;
        }
    }
}

// Closing the last handle kills every process still in the job, so a crashed host cannot leak git children.
internal sealed class JobObject : IGitProcessScope
{
    // An abandoned stdin copy can call Terminate while DisposeAsync disposes the scope; a closed handle value can be
    // reused by another job.
    private readonly object _gate = new();
    private nint _handle;
    internal nint Handle => _handle;

    public JobObject()
    {
        _handle = NativeMethods.CreateJobObjectW(0, null);
        if (_handle == 0)
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.BasicLimitInformation.LimitFlags = NativeMethods.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        if (
            !NativeMethods.SetInformationJobObject(
                _handle,
                NativeMethods.JobObjectExtendedLimitInformation,
                ref info,
                (uint)Unsafe.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()
            )
        )
        {
            var error = Marshal.GetLastPInvokeError();
            _ = NativeMethods.CloseHandle(_handle);
            _handle = 0;
            throw new Win32Exception(error);
        }
    }

    public void Assign(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        ObjectDisposedException.ThrowIf(_handle == 0, this);

        if (!NativeMethods.AssignProcessToJobObject(_handle, process.Handle))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    public void Terminate()
    {
        lock (_gate)
        {
            if (_handle != 0)
                _ = NativeMethods.TerminateJobObject(_handle, 1);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_handle == 0)
                return;
            _ = NativeMethods.CloseHandle(_handle);
            _handle = 0;
        }
    }
}
