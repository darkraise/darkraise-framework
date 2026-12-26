using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

// Puts a running process into a job that allows a fixed number of processes and ends all of them when that process ends.
public static class DqJob
{
    [StructLayout(LayoutKind.Sequential)]
    struct Basic
    {
        public long PerProcess,
            PerJob;
        public uint Flags;
        public UIntPtr Min,
            Max;
        public uint Active;
        public UIntPtr Affinity;
        public uint Priority,
            Scheduling;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Io
    {
        public ulong A,
            B,
            C,
            D,
            E,
            F;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Extended
    {
        public Basic Basic;
        public Io Io;
        public UIntPtr ProcessMemory,
            JobMemory,
            PeakProcess,
            PeakJob;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateJobObjectW(IntPtr security, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetInformationJobObject(IntPtr job, int kind, ref Extended info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, int id);

    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DuplicateHandle(
        IntPtr from,
        IntPtr handle,
        IntPtr to,
        out IntPtr copy,
        uint access,
        bool inherit,
        uint options
    );

    static void Check(bool ok, string what)
    {
        if (!ok)
            throw new Win32Exception(Marshal.GetLastWin32Error(), what);
    }

    public static void Hold(int id, uint most)
    {
        IntPtr job = CreateJobObjectW(IntPtr.Zero, null);
        Check(job != IntPtr.Zero, "CreateJobObject");
        var info = new Extended();
        info.Basic.Flags = 0x2000 | 0x8; // KILL_ON_JOB_CLOSE, ACTIVE_PROCESS
        info.Basic.Active = most;
        Check(SetInformationJobObject(job, 9, ref info, (uint)Marshal.SizeOf<Extended>()), "SetInformationJobObject");
        IntPtr process = OpenProcess(0x0001 | 0x0100 | 0x0040, false, id); // TERMINATE, SET_QUOTA, DUP_HANDLE
        Check(process != IntPtr.Zero, "OpenProcess");
        // The only handle that stays open is the one in the process itself, not inheritable: when it ends, in whatever way, the job closes.
        Check(DuplicateHandle(GetCurrentProcess(), job, process, out _, 0, false, 2), "DuplicateHandle");
        Check(AssignProcessToJobObject(job, process), "AssignProcessToJobObject");
    }
}
