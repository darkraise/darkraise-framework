using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Layout.Text;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls.Web;

// Measures a page's text with DirectWrite (D7): a query resolves to its first family installed or registered (CSS
// generic families as Chrome on Windows maps them), a run's caret offsets come from an unwrapped IDWriteTextLayout's
// cluster widths (system font fallback included), and line metrics from the face's design metrics. With a font file
// override every query resolves to that file's family: the box font of the pixel comparison. Thread-safe.
// It lives here rather than in Graphics/Direct2D because it implements Darkraise.Layout.Text, which the programme-gates
// guard A17 counts as reaching the imaging engine; Controls/Web is that guard's one exclusion (plan decision 9).
[ThemeExempt(
    "A web page draws its own CSS colours, fonts and sizes and Chromium's form-control look, as a browser does, whatever the app theme."
)]
internal sealed class DirectWriteRunMeasurer : IWebTextMeasurer, IDisposable
{
    // DirectWrite's layout box for a run that must not wrap.
    private const float Unbounded = 16_777_216;

    private readonly Lock _lock = new();
    private readonly List<Entry> _fonts = [];
    private readonly Dictionary<FontQuery, FontHandle> _byQuery = [];
    private readonly Dictionary<string, bool> _available = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? _override;

    private sealed class Entry(WebTextFont font, IDWriteTextFormat format)
    {
        internal WebTextFont Font { get; } = font;

        internal IDWriteTextFormat Format { get; } = format;

        internal FontLineMetrics Metrics { get; set; }
    }

    // fontOverride: a font file every query resolves to, or null to resolve each query's families.
    internal DirectWriteRunMeasurer(string? fontOverride = null)
    {
        if (fontOverride is not null)
            _override =
                FontRegistry.RegisterFontFile(fontOverride)
                ?? throw new ArgumentException($"The font file {fontOverride} cannot be loaded.", nameof(fontOverride));
    }

    public FontHandle ResolveFont(FontQuery query)
    {
        lock (_lock)
        {
            if (_byQuery.TryGetValue(query, out FontHandle known))
                return known;
            string family = _override ?? Choose(query.Families);
            var font = new WebTextFont(family, query.Size, (int)query.Weight, query.Slant != FontSlant.Normal);
            var entry = new Entry(font, CreateFormat(font));
            var handle = new FontHandle(_fonts.Count);
            _fonts.Add(entry);
            entry.Metrics = ReadMetrics(entry);
            _byQuery[query] = handle;
            return handle;
        }
    }

    public FontLineMetrics GetMetrics(FontHandle font) => EntryOf(font).Metrics;

    public WebTextFont FontOf(FontHandle font) => EntryOf(font).Font;

    public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics)
    {
        if (caretOffsets.Length < text.Length + 1)
            throw new ArgumentException("The offsets must hold one more entry than the text has units.", nameof(caretOffsets));
        Entry entry = EntryOf(font);
        metrics = entry.Metrics;
        caretOffsets[..(text.Length + 1)].Clear();
        if (text.IsEmpty || !(entry.Font.Size > 0))
            return;
        Measure(entry.Format, text, caretOffsets);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (Entry entry in _fonts)
            {
                IDWriteTextFormat? format = entry.Format;
                ComHelper.Release(ref format);
            }
            _fonts.Clear();
            _byQuery.Clear();
        }
    }

    private Entry EntryOf(FontHandle font)
    {
        lock (_lock)
        {
            if ((uint)font.Value >= (uint)_fonts.Count)
                throw new ArgumentException("The handle is not one this measurer returned.", nameof(font));
            return _fonts[font.Value];
        }
    }

    private string Choose(IReadOnlyList<string> families)
    {
        foreach (string requested in families)
        {
            string family = WebTextMeasurers.WindowsFamily(requested);
            if (!_available.TryGetValue(family, out bool available))
                _available[family] = available =
                    FontRegistry.CollectionFor(family) != IntPtr.Zero || FontRegistry.IsFamilyInstalled(family);
            if (available)
                return family;
        }
        return WebTextMeasurers.DefaultFamily;
    }

    private static IDWriteTextFormat CreateFormat(WebTextFont font)
    {
        Marshal.ThrowExceptionForHR(
            D2DFactoryManager.DWriteFactory.CreateTextFormat(
                font.Family,
                FontRegistry.CollectionFor(font.Family),
                Math.Clamp(font.Weight, 1, 999),
                font.Italic ? (int)DWRITE_FONT_STYLE.Italic : (int)DWRITE_FONT_STYLE.Normal,
                (int)DWRITE_FONT_STRETCH.Normal,
                Math.Max(font.Size, 0.01f),
                "en-us",
                out IDWriteTextFormat format
            )
        );
        Marshal.ThrowExceptionForHR(format.SetWordWrapping(DWRITE_WORD_WRAPPING.NoWrap));
        return format;
    }

    // Caret offsets from the cluster widths of one unwrapped line: every unit of a cluster gets the cluster's start.
    private static unsafe void Measure(IDWriteTextFormat format, ReadOnlySpan<char> text, Span<float> caretOffsets)
    {
        string run = new(text);
        Marshal.ThrowExceptionForHR(
            D2DFactoryManager.DWriteFactory.CreateTextLayout(run, (uint)run.Length, format, Unbounded, Unbounded, out var layout)
        );
        try
        {
            layout.GetClusterMetrics(null, 0, out uint count);
            var clusters = new DWRITE_CLUSTER_METRICS[count];
            fixed (DWRITE_CLUSTER_METRICS* pointer = clusters)
                Marshal.ThrowExceptionForHR(layout.GetClusterMetrics(pointer, count, out count));
            float x = 0;
            int position = 0;
            for (int i = 0; i < count && position < run.Length; i++)
            {
                int length = Math.Min(clusters[i].Length, run.Length - position);
                caretOffsets.Slice(position, length).Fill(x);
                x += clusters[i].Width;
                position += length;
            }
            caretOffsets.Slice(position, run.Length - position).Fill(x);
            caretOffsets[run.Length] = x;
        }
        finally
        {
            ComHelper.Release(ref layout);
        }
    }

    // The face's line metrics at the font's size; the digit zero's advance is measured.
    private static unsafe FontLineMetrics ReadMetrics(Entry entry)
    {
        WebTextFont font = entry.Font;
        DWRITE_FONT_METRICS design = FaceMetrics(font) ?? FallbackDesign;
        float scale = font.Size / Math.Max((int)design.DesignUnitsPerEm, 1);
        Span<float> zero = stackalloc float[2];
        if (font.Size > 0)
            Measure(entry.Format, "0", zero);
        return new FontLineMetrics
        {
            Ascent = design.Ascent * scale,
            Descent = design.Descent * scale,
            LineGap = design.LineGap * scale,
            XHeight = design.XHeight * scale,
            ZeroAdvance = zero[1],
            UnderlineOffset = -design.UnderlinePosition * scale,
            UnderlineThickness = design.UnderlineThickness * scale,
            StrikeoutOffset = design.StrikethroughPosition * scale,
            StrikeoutThickness = design.StrikethroughThickness * scale,
        };
    }

    // Times New Roman's metrics, for a family DirectWrite cannot find in its collection.
    private static readonly DWRITE_FONT_METRICS FallbackDesign = new()
    {
        DesignUnitsPerEm = 2048,
        Ascent = 1825,
        Descent = 443,
        LineGap = 87,
        XHeight = 916,
        UnderlinePosition = -223,
        UnderlineThickness = 100,
        StrikethroughPosition = 530,
        StrikethroughThickness = 100,
    };

    private static unsafe DWRITE_FONT_METRICS? FaceMetrics(WebTextFont font)
    {
        IDWriteFontCollection? collection = null;
        IDWriteFontFamily? family = null;
        IDWriteFont? face = null;
        try
        {
            IntPtr registered = FontRegistry.CollectionFor(font.Family);
            if (registered != IntPtr.Zero)
                collection = ComInterfaceMarshaller<IDWriteFontCollection>.ConvertToManaged((void*)registered);
            else
            {
                if (D2DFactoryManager.DWriteFactory.GetSystemFontCollection(out IntPtr system, checkForUpdates: 0) < 0)
                    return null;
                collection = Adopt<IDWriteFontCollection>(system);
            }
            if (collection is null || collection.FindFamilyName(font.Family, out uint index, out int exists) < 0 || exists == 0)
                return null;
            if (collection.GetFontFamily(index, out family) < 0 || family is null)
                return null;
            int style = font.Italic ? (int)DWRITE_FONT_STYLE.Italic : (int)DWRITE_FONT_STYLE.Normal;
            if (
                family.GetFirstMatchingFont(
                    Math.Clamp(font.Weight, 1, 999),
                    (int)DWRITE_FONT_STRETCH.Normal,
                    style,
                    out nint match
                ) < 0
                || match == 0
            )
                return null;
            face = Adopt<IDWriteFont>(match);
            if (face is null)
                return null;
            face.GetMetrics(out DWRITE_FONT_METRICS metrics);
            return metrics.DesignUnitsPerEm > 0 ? metrics : null;
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            ComHelper.Release(ref face);
            ComHelper.Release(ref family);
            ComHelper.Release(ref collection);
        }
    }

    // Wraps a pointer a call handed over and releases that call's reference; the wrapper keeps its own.
    private static unsafe T? Adopt<T>(IntPtr pointer)
        where T : class
    {
        try
        {
            return ComInterfaceMarshaller<T>.ConvertToManaged((void*)pointer);
        }
        finally
        {
            ComInterfaceMarshaller<T>.Free((void*)pointer);
        }
    }
}
