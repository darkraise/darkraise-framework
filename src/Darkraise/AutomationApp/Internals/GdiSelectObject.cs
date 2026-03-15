using System.Runtime.InteropServices;

namespace Darkraise.AutomationApp.Internals;

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct GdiSelectObject : IDisposable
{
    private IntPtr _dc;
    private IntPtr _old;

    public GdiSelectObject(IntPtr dc, IntPtr obj)
    {
        _old = WinApi.SelectObject(_dc = dc, obj);
    }

    public void Dispose()
    {
        WinApi.SelectObject(_dc, _old);
        _dc = default;
    }
}
