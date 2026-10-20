using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.AutomationApp.Internals;

[StructLayout(LayoutKind.Auto, CharSet = CharSet.Unicode)]
internal sealed class FontDC : MemoryDC
{
    private IntPtr _oldFont;

    public FontDC(IntPtr font)
    {
        _oldFont = NativeMethods.SelectObject(_dc, font);
    }

    public FontDC(int dpi)
        : this(NativeFont.RegularCached(dpi)) { }

    protected override void Dispose(bool disposing)
    {
        if (_oldFont != IntPtr.Zero)
        {
            NativeMethods.SelectObject(_dc, _oldFont);
            _oldFont = default;
        }

        base.Dispose(disposing);
    }

    public SIZE MeasureEP(string s)
    {
        NativeMethods.GetTextExtentPoint32(_dc, s, s.Length, out var psizl);
        return psizl;
    }

    public SIZE MeasureDT(ReadOnlySpan<char> s, TFFlags format, int wrapWidth = 0)
    {
        if (s.Length == 0)
            return default;

        RECT lprc = new(0, 0, wrapWidth, 0);
        NativeMethods.DrawText(_dc, s, ref lprc, format | TFFlags.CALCRECT);
        return new SIZE(lprc.Width + 1, lprc.Height);
    }
}
