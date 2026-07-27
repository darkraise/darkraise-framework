namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;

/// <summary>
/// Measures text dimensions using DirectWrite without requiring an active render target.
/// Caches IDWriteTextFormat objects across calls to avoid per-call COM allocations.
/// </summary>
internal sealed class DWriteTextMeasurer
{
    internal static readonly DWriteTextMeasurer Instance = new();

    // The cached IDWriteTextFormat COM objects are owned for process lifetime and never released, so
    // every extra instance permanently leaks one format per distinct key it measures. Callers must
    // reach text measurement through Instance; this counter lets tests pin that.
    private static int _constructed;

    internal static int ConstructedCountForTest => Volatile.Read(ref _constructed);

    internal DWriteTextMeasurer() => Interlocked.Increment(ref _constructed);

    // Instance is a process-wide singleton reached from every thread that measures text
    // (paint, layout, and offscreen capture can all run concurrently in tests), so the cache
    // needs the same lock-around-check-then-create discipline as FontRegistry's COM caches.
    private readonly object _cacheLock = new();

    private readonly Dictionary<
        (string Family, float Size, int Style, bool Wrap, IntPtr Collection),
        IDWriteTextFormat
    > _formatCache = [];

    public (float Width, float Height) MeasureText(
        string text,
        string fontFamily,
        float fontSize,
        int fontStyle,
        float maxWidth = 10000f,
        bool wordWrap = false
    )
    {
        // Same DirectWrite boundary as Direct2DDrawingContext.MeasureText — see that method's
        // comment for the full rationale. Clamped once here so the recursive empty-text call below,
        // and every other caller reaching this ctx-free singleton (e.g. Field auto-width), inherits
        // the floor.
        if (float.IsNaN(maxWidth) || maxWidth < 1f)
            maxWidth = 1f;

        if (string.IsNullOrEmpty(text))
        {
            var (_, lineHeight) = MeasureText("M", fontFamily, fontSize, fontStyle, maxWidth, wordWrap);
            return (0, lineHeight);
        }

        var format = GetOrCreateFormat(fontFamily, fontSize, fontStyle, wordWrap);

        int hr = D2DFactoryManager.DWriteFactory.CreateTextLayout(
            text,
            (uint)text.Length,
            format,
            maxWidth,
            10000f,
            out var layout
        );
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

    /// <summary>
    /// Map a horizontal pixel offset to the character index it lands on.
    /// Single DirectWrite call (HitTestPoint is O(1) over the laid-out text),
    /// replacing the per-character substring measurement loop callers used to
    /// implement themselves.
    /// </summary>
    public unsafe int HitTestPoint(
        string text,
        string fontFamily,
        float fontSize,
        int fontStyle,
        float pointX,
        float pointY,
        float maxWidth = 10000f,
        bool wordWrap = false
    )
    {
        if (string.IsNullOrEmpty(text) || pointX <= 0)
            return 0;

        var format = GetOrCreateFormat(fontFamily, fontSize, fontStyle, wordWrap);

        int hr = D2DFactoryManager.DWriteFactory.CreateTextLayout(
            text,
            (uint)text.Length,
            format,
            maxWidth,
            10000f,
            out var layout
        );
        Marshal.ThrowExceptionForHR(hr);

        try
        {
            DWRITE_HIT_TEST_METRICS metrics = default;
            hr = layout.HitTestPoint(pointX, pointY, out int isTrailing, out _, (IntPtr)(&metrics));
            Marshal.ThrowExceptionForHR(hr);

            int charIndex = (int)metrics.TextPosition;
            // A trailing hit means the click landed on the right half of the
            // glyph — the caret should snap to the position AFTER that glyph.
            if (isTrailing != 0)
                charIndex += (int)metrics.Length;
            // Clamp defensively — DWrite may report positions past the text
            // length for clicks beyond the layout right edge.
            return Math.Clamp(charIndex, 0, text.Length);
        }
        finally
        {
            ComHelper.Release(ref layout);
        }
    }

    /// <summary>
    /// Wires the DirectWrite ellipsis sign onto <paramref name="format"/> so single-line text that
    /// overflows its layout box trims to "…" at the trailing edge instead of a hard mid-glyph clip
    /// (design-system.md §13.3; review finding CL-29). Shared by <see cref="Direct2DDrawingContext"/>
    /// and exercised directly in tests so the interop path is covered without a live render target —
    /// <see cref="IDWriteTextFormat.SetTrimming"/> takes a native <c>DWRITE_TRIMMING*</c>, passed via
    /// the same stack-address pattern <see cref="HitTestPoint"/> uses for
    /// <see cref="DWRITE_HIT_TEST_METRICS"/>, since the struct is never marshaled by the source
    /// generator itself.
    /// </summary>
    public static unsafe void ApplyEllipsisTrimming(IDWriteTextFormat format)
    {
        int hr = D2DFactoryManager.DWriteFactory.CreateEllipsisTrimmingSign(format, out var sign);
        Marshal.ThrowExceptionForHR(hr);
        // CreateEllipsisTrimmingSign hands back a sign we own (refcount 1). SetTrimming AddRefs its
        // own copy, so we must release ours on both the success and error paths or leak one native
        // object per distinct trim-enabled format (same discipline as HitTestPoint's layout release).
        try
        {
            var trimming = new DWRITE_TRIMMING { Granularity = DWRITE_TRIMMING_GRANULARITY.Character };
            hr = format.SetTrimming((IntPtr)(&trimming), sign);
            Marshal.ThrowExceptionForHR(hr);
        }
        finally
        {
            if (sign != IntPtr.Zero)
                Marshal.Release(sign);
        }
    }

    private IDWriteTextFormat GetOrCreateFormat(string fontFamily, float fontSize, int fontStyle, bool wordWrap)
    {
        // Cascadia Mono -> Consolas when the former isn't installed (design-system.md §4); every
        // other family passes through unchanged.
        fontFamily = FontRegistry.ResolveMonoFallback(fontFamily);

        // Key on the resolved collection so a font registered after a cache entry exists
        // stops serving the stale system-collection fallback format.
        var collection = FontRegistry.CollectionFor(fontFamily);
        var key = (fontFamily, fontSize, fontStyle, wordWrap, collection);

        lock (_cacheLock)
        {
            if (_formatCache.TryGetValue(key, out var cached))
                return cached;

            // fontStyle: bit 0 = bold, bit 1 = italic, bits 16+ = an explicit DWRITE weight (100-900).
            int wbits = (fontStyle >> 16) & 0x3FF;
            var weight =
                wbits >= 100 ? (DWRITE_FONT_WEIGHT)wbits
                : (fontStyle & 1) != 0 ? DWRITE_FONT_WEIGHT.Bold
                : DWRITE_FONT_WEIGHT.Normal;
            var style = (fontStyle & 2) != 0 ? DWRITE_FONT_STYLE.Italic : DWRITE_FONT_STYLE.Normal;

            int hr = D2DFactoryManager.DWriteFactory.CreateTextFormat(
                fontFamily,
                collection,
                (int)weight,
                (int)style,
                (int)DWRITE_FONT_STRETCH.Normal,
                fontSize,
                "en-us",
                out var format
            );
            Marshal.ThrowExceptionForHR(hr);

            format.SetWordWrapping(wordWrap ? DWRITE_WORD_WRAPPING.Wrap : DWRITE_WORD_WRAPPING.NoWrap);

            _formatCache[key] = format;
            return format;
        }
    }
}
