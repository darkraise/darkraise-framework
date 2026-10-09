using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.AutomationApp.Internals;

[StructLayout(LayoutKind.Auto, CharSet = CharSet.Unicode)]
internal sealed class FontDC : MemoryDC
{
    private IntPtr _oldFont;

    public FontDC(IntPtr font)
    {
        _oldFont = WinApi.SelectObject(_dc, font);
    }

    public FontDC(int dpi)
        : this(NativeFont.RegularCached(dpi)) { }

    protected override void Dispose(bool disposing)
    {
        if (_oldFont != IntPtr.Zero)
        {
            WinApi.SelectObject(_dc, _oldFont);
            _oldFont = default;
        }

        base.Dispose(disposing);
    }

    public WinApi.SIZE MeasureEP(string s)
    {
        WinApi.GetTextExtentPoint32(_dc, s, s.Length, out var psizl);
        return psizl;
    }

    public WinApi.SIZE MeasureDT(ReadOnlySpan<char> s, WinApi.TFFlags format, int wrapWidth = 0)
    {
        if (s.Length == 0)
            return default;

        WinApi.WINRECT lprc = new(0, 0, wrapWidth, 0);
        WinApi.DrawText(_dc, s, ref lprc, format | WinApi.TFFlags.CALCRECT);
        return new WinApi.SIZE(lprc.Width + 1, lprc.Height);
    }
}
