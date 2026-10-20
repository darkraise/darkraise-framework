using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.AutomationApp.Internals;

[StructLayout(LayoutKind.Auto, CharSet = CharSet.Unicode)]
internal sealed class NativeFont : IDisposable
{
    private IntPtr _h;
    private int _heightOnScreen;

    private static readonly ConcurrentDictionary<int, NativeFont> _d = new();

    public IntPtr Handle => _h;

    public int HeightOnScreen
    {
        get
        {
            if (_heightOnScreen == 0)
            {
                using FontDC fontDC = new(_h);
                _heightOnScreen = fontDC.MeasureEP("A").Height;
            }

            return _heightOnScreen;
        }
    }

    public NativeFont(IntPtr handle)
    {
        _h = handle;
    }

    public static implicit operator IntPtr(NativeFont? f) => f?._h ?? IntPtr.Zero;

    ~NativeFont() => _Dispose();

    public void Dispose()
    {
        _Dispose();
        GC.SuppressFinalize(this);
    }

    private void _Dispose()
    {
        if (_h != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_h);
            _h = default;
        }
    }

    public NativeFont(int dpi, string name, int height, bool bold = false, bool italic = false)
    {
        _h = NativeMethods.CreateFontW(
            -(int)((long)height * dpi / 72),
            0,
            0,
            0,
            bold ? 700 : 0,
            italic ? 1u : 0u,
            0,
            0,
            1,
            0,
            0,
            0,
            0,
            name
        );
    }

    public unsafe NativeFont(int dpi, bool bold, bool italic, int height = 0)
    {
        LOGFONT lplf = default;
        NativeMethods.SystemParametersInfo(NativeConstants.SPI_GETICONTITLELOGFONT, (uint)sizeof(LOGFONT), (nint)(&lplf), 0);
        if (bold)
            lplf.lfWeight = 700;
        if (italic)
            lplf.lfItalic = 1;
        if (height != 0)
            lplf.lfHeight = -(int)((long)height * dpi / 72);
        _h = NativeMethods.CreateFontIndirect(in lplf);
    }

    private static NativeFont _CreateCached(int flags)
    {
        int dpi = flags & 0xFFFF;
        bool bold = (flags & 0x10000) != 0;
        bool italic = (flags & 0x20000) != 0;
        return new NativeFont(dpi, bold, italic);
    }

    internal static NativeFont RegularCached(int dpi) => _d.GetOrAdd(dpi, i => _CreateCached(i));

    internal static NativeFont BoldCached(int dpi) => _d.GetOrAdd(dpi | 0x10000, i => _CreateCached(i));
}
