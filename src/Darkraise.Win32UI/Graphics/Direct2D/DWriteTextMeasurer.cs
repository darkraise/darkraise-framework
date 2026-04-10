namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;

/// <summary>
/// Measures text dimensions using DirectWrite without requiring an active render target.
/// Caches IDWriteTextFormat objects across calls to avoid per-call COM allocations.
/// </summary>
internal sealed class DWriteTextMeasurer
{
    internal static readonly DWriteTextMeasurer Instance = new();

    private readonly Dictionary<(string Family, float Size, int Style, bool Wrap), IDWriteTextFormat> _formatCache = [];

    public (float Width, float Height) MeasureText(string text, string fontFamily,
        float fontSize, int fontStyle, float maxWidth = 10000f, bool wordWrap = false)
    {
        if (string.IsNullOrEmpty(text))
        {
            var (_, lineHeight) = MeasureText("M", fontFamily, fontSize, fontStyle, maxWidth, wordWrap);
            return (0, lineHeight);
        }

        var format = GetOrCreateFormat(fontFamily, fontSize, fontStyle, wordWrap);

        int hr = D2DFactoryManager.DWriteFactory.CreateTextLayout(
            text, (uint)text.Length, format, maxWidth, 10000f, out var layout);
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

    private IDWriteTextFormat GetOrCreateFormat(string fontFamily, float fontSize, int fontStyle, bool wordWrap)
    {
        var key = (fontFamily, fontSize, fontStyle, wordWrap);
        if (_formatCache.TryGetValue(key, out var cached))
            return cached;

        var weight = (fontStyle & 1) != 0 ? DWRITE_FONT_WEIGHT.Bold : DWRITE_FONT_WEIGHT.Normal;
        var style = (fontStyle & 2) != 0 ? DWRITE_FONT_STYLE.Italic : DWRITE_FONT_STYLE.Normal;

        int hr = D2DFactoryManager.DWriteFactory.CreateTextFormat(fontFamily, IntPtr.Zero,
            (int)weight, (int)style, (int)DWRITE_FONT_STRETCH.Normal,
            fontSize, "en-us", out var format);
        Marshal.ThrowExceptionForHR(hr);

        format.SetWordWrapping(wordWrap ? DWRITE_WORD_WRAPPING.Wrap : DWRITE_WORD_WRAPPING.NoWrap);

        _formatCache[key] = format;
        return format;
    }
}
