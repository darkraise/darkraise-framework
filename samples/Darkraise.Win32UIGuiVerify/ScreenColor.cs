namespace Darkraise.Win32UIGuiVerify;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// A pixel read back off the composited desktop. Opaque by construction — GDI's
/// <c>GetPixel</c> has no alpha channel, which is exactly why comparisons against a theme token
/// use only RGB.
/// </summary>
internal readonly record struct ScreenColor(byte R, byte G, byte B)
{
    /// <summary>From a COLORREF (<c>0x00BBGGRR</c>) as returned by <c>GetPixel</c>.</summary>
    public static ScreenColor FromColorRef(uint colorRef) =>
        new((byte)(colorRef & 0xFF), (byte)((colorRef >> 8) & 0xFF), (byte)((colorRef >> 16) & 0xFF));

    /// <summary>The opaque RGB of a theme token, dropping alpha (the screen has none).</summary>
    public static ScreenColor FromToken(Color c) => new(c.R, c.G, c.B);

    public int MaxChannelDelta(ScreenColor other) =>
        Math.Max(Math.Abs(R - other.R), Math.Max(Math.Abs(G - other.G), Math.Abs(B - other.B)));

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";
}
