using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.AutomationApp.Internals;

[StructLayout(LayoutKind.Auto, CharSet = CharSet.Unicode)]
internal class MemoryDC : IDisposable
{
    protected IntPtr _dc;

    public bool Is0 => _dc == IntPtr.Zero;

    public MemoryDC()
        : this(IntPtr.Zero) { }

    public MemoryDC(IntPtr dc)
    {
        _dc = WinApi.CreateCompatibleDC(dc);
    }

    public static implicit operator IntPtr(MemoryDC dc) => dc._dc;

    public void Dispose()
    {
        Dispose(disposing: true);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_dc != IntPtr.Zero)
        {
            WinApi.DeleteDC(_dc);
            _dc = default;
        }
    }
}
