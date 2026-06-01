namespace Darkraise.Win32UI.Legacy.Graphics;

using Darkraise.Win32UI.Legacy.Core;

/// <summary>
/// <see cref="ITextMeasurer"/> implementation using a temporary GDI+ graphics from a screen DC.
/// </summary>
internal sealed class GdiPlusTextMeasurer : ITextMeasurer
{
    public (float Width, float Height) MeasureText(
        string text,
        string fontFamily,
        float fontSize,
        int fontStyle,
        float maxWidth = 10000f
    )
    {
        var hdc = NativeMethods.GetDC(IntPtr.Zero);
        var graphics = GdiPlusRenderer.CreateGraphicsFromHdc(hdc);
        try
        {
            return GdiPlusRenderer.MeasureText(graphics, text, fontFamily, fontSize, fontStyle, maxWidth);
        }
        finally
        {
            GdiPlusRenderer.DeleteGraphics(graphics);
            NativeMethods.ReleaseDC(IntPtr.Zero, hdc);
        }
    }
}
