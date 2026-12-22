namespace Darkraise.Win32UI.Tests;

using System.Runtime.InteropServices;

/// <summary>
/// The processor time the calling thread has used, for the budget of work that runs on that thread alone. Wall-clock also
/// counts the time the thread waits for a core, which measures the other programs on the machine.
/// </summary>
internal static class ThreadCpuTime
{
    internal static TimeSpan Now()
    {
        if (!GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user))
            throw new InvalidOperationException("GetThreadTimes failed.");
        return TimeSpan.FromTicks(kernel + user);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetThreadTimes(nint thread, out long creation, out long exit, out long kernel, out long user);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();
}
