using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls.Web;

// Measures a page's text with DirectWrite (D7): a query resolves to its first family installed or registered (CSS
// generic families and the names of single faces as Chrome on Windows maps them), a run's caret offsets come from an
// unwrapped IDWriteTextLayout's cluster widths (system font fallback included), and line metrics from the face's design
// metrics. With a font file override every query resolves to that file's family: the box font of the pixel comparison.
// Thread-safe.
[ThemeExempt(
    "A web page draws its own CSS colours, fonts and sizes and Chromium's form-control look, as a browser does, whatever the app theme."
)]
internal sealed class DirectWriteRunMeasurer : IWebTextMeasurer, IDisposable
{
    // DirectWrite's layout box for a run that must not wrap.
    private const float Unbounded = 16_777_216;

    // More than a page shows at a time. A script can set a new font size in every frame, and layouts keep their handles, so
    // the fonts stay and their formats are made again when needed.
    internal const int MostFormats = 256;

    private const int MostCharacters = 4096;

    private readonly Lock _lock = new();
    private readonly List<Entry> _fonts = [];
    private readonly Dictionary<FontQuery, FontHandle> _byQuery = [];

    // A format that drops out is left to its finalizer: another thread may be measuring with it.
    private readonly NativeLru<WebTextFont, IDWriteTextFormat> _formats = new(MostFormats);
    private readonly Dictionary<string, bool> _available = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Family, int CodePoint), bool> _characters = [];
    private readonly Dictionary<(string Name, float Size), FontHandle?> _installed = [];
    private readonly string? _override;

    private readonly record struct Entry(WebTextFont Font, FontLineMetrics Metrics);

    // fontOverride: a font file every query resolves to, or null to resolve each query's families.
    internal DirectWriteRunMeasurer(string? fontOverride = null)
    {
        if (fontOverride is not null)
            _override =
                FontRegistry.RegisterFontFile(fontOverride)
                ?? throw new ArgumentException($"The font file {fontOverride} cannot be loaded.", nameof(fontOverride));
    }

    internal int FormatCountForTest => _formats.Count;

    public FontHandle ResolveFont(FontQuery query)
    {
        lock (_lock)
        {
            if (_byQuery.TryGetValue(query, out FontHandle known))
                return known;
            WebFontFace face = _override is { } only ? new WebFontFace(only) : Choose(query.Families);
            return _byQuery[query] = Add(
                new WebTextFont(
                    face.Family,
                    query.Size,
                    face.WeightFor((int)query.Weight),
                    query.Slant != FontSlant.Normal,
                    face.Stretch
                )
            );
        }
    }

    // Under the lock.
    private FontHandle Add(WebTextFont font)
    {
        _fonts.Add(new Entry(font, ReadMetrics(font)));
        return new FontHandle(_fonts.Count - 1);
    }

    public bool HasCharacter(string family, int codePoint)
    {
        lock (_lock)
        {
            if (
                _override is not null
                || WebTextMeasurers.WindowsFamily(family) is not { } name
                || WebFontNames.Find(name, IsAvailable, IsRegistered) is not { } face
            )
                return false;
            if (_characters.TryGetValue((face.Family, codePoint), out bool known))
                return known;
            if (_characters.Count >= MostCharacters)
                _characters.Clear();
            return _characters[(face.Family, codePoint)] = Shows(new WebTextFont(face.Family, 16, 400, false), codePoint);
        }
    }

    // By the full name alone: a font's PostScript name is not looked for.
    public FontHandle? ResolveInstalled(string name, float size)
    {
        lock (_lock)
        {
            if (_override is not null)
                return null;
            if (_installed.TryGetValue((name, size), out FontHandle? known))
                return known;
            (string family, bool isItalic) = Without(name, " Italic");
            (family, bool isBold) = Without(family, " Bold");
            WebFontFace? face =
                WebFontNames.Find(name, IsAvailable, IsRegistered)
                ?? (isBold || isItalic ? WebFontNames.Find(family, IsAvailable, IsRegistered) : null);
            if (_installed.Count >= MostCharacters)
                _installed.Clear();
            return _installed[(name, size)] = face is { } found
                ? Add(new WebTextFont(found.Family, size, found.WeightFor(isBold ? 700 : 400), isItalic, found.Stretch))
                : null;
        }

        static (string, bool) Without(string text, string end) =>
            text.EndsWith(end, StringComparison.OrdinalIgnoreCase) ? (text[..^end.Length], true) : (text, false);
    }

    public FontLineMetrics GetMetrics(FontHandle font) => EntryOf(font).Metrics;

    public WebTextFont FontOf(FontHandle font) => EntryOf(font).Font;

    public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics) =>
        MeasureRun(font, text, context: null, caretOffsets, out metrics);

    public void MeasureRun(
        FontHandle font,
        ReadOnlySpan<char> text,
        TextRunContext? context,
        Span<float> caretOffsets,
        out FontLineMetrics metrics
    )
    {
        if (caretOffsets.Length < text.Length + 1)
            throw new ArgumentException("The offsets must hold one more entry than the text has units.", nameof(caretOffsets));
        Entry entry = EntryOf(font);
        metrics = entry.Metrics;
        caretOffsets[..(text.Length + 1)].Clear();
        if (text.IsEmpty || !(entry.Font.Size > 0))
            return;
        IDWriteTextFormat format = FormatOf(entry.Font);
        if (context is null)
            Measure(format, text, caretOffsets);
        else
            Measure(format, DirectedText.Of(text, context), caretOffsets);
    }

    public bool TryWriteOutline(FontHandle font, string text, IReadOnlyList<float> advances, IGlyphOutlineSink sink) =>
        TryWriteOutline(font, text, context: null, advances, sink);

    public bool TryWriteOutline(
        FontHandle font,
        string text,
        TextRunContext? context,
        IReadOnlyList<float> advances,
        IGlyphOutlineSink sink
    )
    {
        WebTextFont drawn = EntryOf(font).Font;
        if (!DisplayListPainter.Draws(drawn.Size))
            return false;
        TextPiece[] pieces = TextPiece.Shape(
            text,
            context,
            advances,
            (piece, clusters, around) => ShapedText.Create(piece, drawn.Family, drawn.Size, drawn.FontStyle, clusters, around)
        );
        foreach (TextPiece piece in pieces)
            using (piece.Text)
                piece.WriteOutline(sink);
        return true;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _formats.Clear();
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

    private WebFontFace Choose(IReadOnlyList<string> families)
    {
        foreach (string requested in families)
            if (
                WebTextMeasurers.WindowsFamily(requested) is { } family
                && WebFontNames.Find(family, IsAvailable, IsRegistered) is { } face
            )
                return face;
        return new WebFontFace(WebTextMeasurers.DefaultFamily);
    }

    private bool IsAvailable(string family)
    {
        if (!_available.TryGetValue(family, out bool available))
            _available[family] = available = IsRegistered(family) || FontRegistry.IsFamilyInstalled(family);
        return available;
    }

    private static bool IsRegistered(string family) => FontRegistry.CollectionFor(family) != IntPtr.Zero;

    private static int StretchOf(WebTextFont font) => font.Stretch > 0 ? font.Stretch : (int)DWRITE_FONT_STRETCH.Normal;

    private IDWriteTextFormat FormatOf(WebTextFont font)
    {
        lock (_lock)
        {
            if (!_formats.TryGet(font, out var format))
                _formats.Add(font, format = CreateFormat(font));
            return format;
        }
    }

    private static IDWriteTextFormat CreateFormat(WebTextFont font)
    {
        Marshal.ThrowExceptionForHR(
            D2DFactoryManager.DWriteFactory.CreateTextFormat(
                font.Family,
                FontRegistry.CollectionFor(font.Family),
                Math.Clamp(font.Weight, 1, 999),
                font.Italic ? (int)DWRITE_FONT_STYLE.Italic : (int)DWRITE_FONT_STYLE.Normal,
                StretchOf(font),
                Math.Max(font.Size, 0.01f),
                "en-us",
                out IDWriteTextFormat format
            )
        );
        Marshal.ThrowExceptionForHR(format.SetWordWrapping(DWRITE_WORD_WRAPPING.NoWrap));
        SymbolFallback.Use(format);
        return format;
    }

    // Caret offsets from the cluster widths of one unwrapped line: every unit of a cluster gets the cluster's start.
    private static void Measure(IDWriteTextFormat format, ReadOnlySpan<char> text, Span<float> caretOffsets)
    {
        DWRITE_CLUSTER_METRICS[] clusters = ClustersOf(format, new string(text));
        float x = 0;
        int position = 0;
        for (int i = 0; i < clusters.Length && position < text.Length; i++)
        {
            int length = Math.Min(clusters[i].Length, text.Length - position);
            caretOffsets.Slice(position, length).Fill(x);
            x += clusters[i].Width;
            position += length;
        }
        caretOffsets[position..text.Length].Fill(x);
        caretOffsets[text.Length] = x;
    }

    private static void Measure(IDWriteTextFormat format, DirectedText run, Span<float> caretOffsets)
    {
        DWRITE_CLUSTER_METRICS[] clusters = ClustersOf(format, run.Text);
        while (run.Separated(DirectedText.ClusterStarts(clusters, run.Text.Length)) is { } separated)
        {
            run = separated;
            clusters = ClustersOf(format, run.Text);
        }
        run.WriteCarets(clusters, caretOffsets);
    }

    private static unsafe DWRITE_CLUSTER_METRICS[] ClustersOf(IDWriteTextFormat format, string run)
    {
        Marshal.ThrowExceptionForHR(
            D2DFactoryManager.DWriteFactory.CreateTextLayout(run, (uint)run.Length, format, Unbounded, Unbounded, out var layout)
        );
        try
        {
            EmojiSequences.UseEmojiFont(layout, run);
            layout.GetClusterMetrics(null, 0, out uint count);
            var clusters = new DWRITE_CLUSTER_METRICS[count];
            fixed (DWRITE_CLUSTER_METRICS* pointer = clusters)
                Marshal.ThrowExceptionForHR(layout.GetClusterMetrics(pointer, count, out count));
            return clusters;
        }
        finally
        {
            ComHelper.Release(ref layout);
        }
    }

    // The face's line metrics at the font's size. The advances of the digit zero and of x, which Chrome on Windows takes for the
    // average character, are measured; a font without the letter, where a fallback font's would be, has the height of an x.
    private FontLineMetrics ReadMetrics(WebTextFont font)
    {
        DWRITE_FONT_METRICS design = FaceMetrics(font, out int glyphBoxWidth, out bool hasX) ?? FallbackDesign;
        float scale = font.Size / Math.Max((int)design.DesignUnitsPerEm, 1);
        return new FontLineMetrics
        {
            Ascent = design.Ascent * scale,
            Descent = design.Descent * scale,
            LineGap = design.LineGap * scale,
            XHeight = design.XHeight * scale,
            CapHeight = (design.CapHeight > 0 ? design.CapHeight : design.Ascent) * scale,
            ZeroAdvance = AdvanceOf(font, "0"),
            AverageAdvance = hasX ? AdvanceOf(font, "x") : design.XHeight * scale,
            MaxAdvance = glyphBoxWidth * scale,
            UnderlineOffset = -design.UnderlinePosition * scale,
            UnderlineThickness = design.UnderlineThickness * scale,
            StrikeoutOffset = design.StrikethroughPosition * scale,
            StrikeoutThickness = design.StrikethroughThickness * scale,
        };
    }

    private float AdvanceOf(WebTextFont font, string character)
    {
        Span<float> carets = stackalloc float[2];
        if (font.Size > 0)
            Measure(FormatOf(font), character, carets);
        return carets[1];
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

    private static DWRITE_FONT_METRICS? FaceMetrics(WebTextFont font, out int glyphBoxWidth, out bool hasX)
    {
        glyphBoxWidth = 0;
        hasX = true;
        nint match = Match(font);
        if (match == 0)
            return null;
        glyphBoxWidth = GlyphBoxWidth(match);
        hasX = HasCharacter(match, 'x');
        IDWriteFont? face = Adopt<IDWriteFont>(match);
        if (face is null)
            return null;
        try
        {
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
        }
    }

    private static bool Shows(WebTextFont font, int codePoint)
    {
        nint match = Match(font);
        if (match == 0)
            return false;
        try
        {
            return HasCharacter(match, codePoint);
        }
        finally
        {
            Marshal.Release(match);
        }
    }

    // DirectWrite's IDWriteFont of a font, which the caller releases; 0 where there is none.
    private static unsafe nint Match(WebTextFont font)
    {
        IDWriteFontCollection? collection = null;
        IDWriteFontFamily? family = null;
        try
        {
            IntPtr registered = FontRegistry.CollectionFor(font.Family);
            if (registered != IntPtr.Zero)
                collection = ComInterfaceMarshaller<IDWriteFontCollection>.ConvertToManaged((void*)registered);
            else
            {
                if (D2DFactoryManager.DWriteFactory.GetSystemFontCollection(out IntPtr system, checkForUpdates: 0) < 0)
                    return 0;
                collection = Adopt<IDWriteFontCollection>(system);
            }
            if (collection is null || collection.FindFamilyName(font.Family, out uint index, out int exists) < 0 || exists == 0)
                return 0;
            if (collection.GetFontFamily(index, out family) < 0 || family is null)
                return 0;
            int style = font.Italic ? (int)DWRITE_FONT_STYLE.Italic : (int)DWRITE_FONT_STYLE.Normal;
            return family.GetFirstMatchingFont(Math.Clamp(font.Weight, 1, 999), StretchOf(font), style, out nint match) < 0
                ? 0
                : match;
        }
        catch (COMException)
        {
            return 0;
        }
        finally
        {
            ComHelper.Release(ref family);
            ComHelper.Release(ref collection);
        }
    }

    // The width of the box around all the glyphs of a font, in design units; 0 where DirectWrite does not say.
    private static unsafe int GlyphBoxWidth(IntPtr font)
    {
        var iid = new Guid("acd16696-8c14-4f5d-877e-fe3fc1d32738");
        if (Marshal.QueryInterface(font, in iid, out IntPtr font1) < 0)
            return 0;
        try
        {
            // dwrite_1.h: IDWriteFont1::GetMetrics comes after IDWriteFont's slots (3-13). It fills the 48 bytes of a
            // DWRITE_FONT_METRICS1: ten 16-bit values, then the left, top, right and bottom of the box, and more.
            int* metrics = stackalloc int[12];
            ((delegate* unmanaged[Stdcall]<IntPtr, int*, void>)(*(void***)font1)[14])(font1, metrics);
            short* values = (short*)metrics;
            return values[12] - values[10];
        }
        finally
        {
            Marshal.Release(font1);
        }
    }

    // Whether a font has a character. A symbol font is taken to, as its characters are mapped to the letters.
    private static unsafe bool HasCharacter(IntPtr font, int codePoint)
    {
        // dwrite.h: IDWriteFont::IsSymbolFont is slot 7 and HasCharacter slot 12.
        void** methods = *(void***)font;
        if (((delegate* unmanaged[Stdcall]<IntPtr, int>)methods[7])(font) != 0)
            return true;
        int exists;
        int result = ((delegate* unmanaged[Stdcall]<IntPtr, uint, int*, int>)methods[12])(font, (uint)codePoint, &exists);
        return result < 0 || exists != 0;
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
