namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;

/// <summary>
/// ITextMeasurer implementation using DirectWrite.
/// Measures text dimensions without requiring an active render target.
/// </summary>
internal sealed class DWriteTextMeasurer : ITextMeasurer
{
    public (float Width, float Height) MeasureText(string text, string fontFamily,
        float fontSize, int fontStyle, float maxWidth = 10000f)
    {
        if (string.IsNullOrEmpty(text)) return (0, fontSize + 4);

        var factory = D2DFactoryManager.DWriteFactory;
        var weight = fontStyle >= 1 ? DWRITE_FONT_WEIGHT.Bold : DWRITE_FONT_WEIGHT.Normal;
        var style = fontStyle >= 2 ? DWRITE_FONT_STYLE.Italic : DWRITE_FONT_STYLE.Normal;

        int hr = factory.CreateTextFormat(fontFamily, IntPtr.Zero,
            (int)weight, (int)style, (int)DWRITE_FONT_STRETCH.Normal,
            fontSize, "en-us", out var format);
        Marshal.ThrowExceptionForHR(hr);

        try
        {
            hr = factory.CreateTextLayout(text, (uint)text.Length, format,
                maxWidth, 10000f, out var layout);
            Marshal.ThrowExceptionForHR(hr);

            try
            {
                layout.GetMetrics(out var metrics);
                return (metrics.WidthIncludingTrailingWhitespace, metrics.Height);
            }
            finally
            {
                ComHelper.Release(ref layout);
            }
        }
        finally
        {
            ComHelper.Release(ref format);
        }
    }
}
