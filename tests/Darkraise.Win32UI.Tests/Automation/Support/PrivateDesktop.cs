using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Tests.Automation.Support;

/// <summary>
/// A desktop of the test's own that is never switched to, so nobody ever sees a window on it, whatever state it takes.
/// </summary>
internal sealed class PrivateDesktop : IDisposable
{
    const uint DESKTOP_ALL_ACCESS = 0x01FF;

    readonly nint _handle;

    public PrivateDesktop()
    {
        _handle = CreateDesktopW(Name, 0, 0, 0, DESKTOP_ALL_ACCESS, 0);
        if (_handle == 0)
            throw new Win32Exception();
    }

    public string Name { get; } = $"DrTest-{Guid.NewGuid():N}";

    /// <summary>Puts the calling thread on this desktop. A thread that already has a window cannot change its desktop.</summary>
    public void Enter()
    {
        if (!SetThreadDesktop(_handle))
            throw new Win32Exception();
    }

    public void Dispose() => CloseDesktop(_handle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern nint CreateDesktopW(string name, nint device, nint mode, uint flags, uint access, nint security);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetThreadDesktop(nint desktop);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CloseDesktop(nint desktop);
}
