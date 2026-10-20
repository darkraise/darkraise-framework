using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.AutomationApp.Internals;

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct GdiSelectObject : IDisposable
{
    private IntPtr _dc;
    private IntPtr _old;

    public GdiSelectObject(IntPtr dc, IntPtr obj)
    {
        _old = NativeMethods.SelectObject(_dc = dc, obj);
    }

    public void Dispose()
    {
        NativeMethods.SelectObject(_dc, _old);
        _dc = default;
    }
}
