namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;

internal static class DirectWriteShaper
{
    public static unsafe ShapedText Shape(
        string text,
        string fontFamily,
        float emSize,
        int fontStyle,
        ReadOnlySpan<TextCluster> clusters
    )
    {
        Validate(text, fontFamily, emSize, clusters);
        IDWriteTextFormat? format = null;
        IDWriteTextLayout? layout = null;
        using var capture = new GlyphCapture(text.Length);
        try
        {
            fontFamily = FontRegistry.ResolveMonoFallback(fontFamily);
            int weight = (fontStyle >> 16) & 0x3ff;
            if (weight < 100)
                weight = (fontStyle & 1) != 0 ? 700 : 400;
            var factory = D2DFactoryManager.DWriteFactory;
            Marshal.ThrowExceptionForHR(
                factory.CreateTextFormat(
                    fontFamily,
                    FontRegistry.CollectionFor(fontFamily),
                    weight,
                    (fontStyle & 2) != 0 ? 2 : 0,
                    StretchOf(fontStyle),
                    emSize,
                    "en-us",
                    out format
                )
            );
            Marshal.ThrowExceptionForHR(format.SetWordWrapping(DWRITE_WORD_WRAPPING.NoWrap));
            SymbolFallback.Use(format, fontStyle);
            Marshal.ThrowExceptionForHR(
                factory.CreateTextLayout(text, (uint)text.Length, format, 16_777_216, 16_777_216, out layout)
            );
            EmojiSequences.UseEmojiFont(layout, text);
            DWRITE_LINE_METRICS metrics;
            Marshal.ThrowExceptionForHR(layout.GetLineMetrics((IntPtr)(&metrics), 1, out uint lines));
            if (lines != 1)
                throw new ArgumentException("Shaped text must occupy a single line.", nameof(text));
            void* renderer = ComInterfaceMarshaller<IDWriteTextRenderer>.ConvertToUnmanaged(capture);
            try
            {
                Marshal.ThrowExceptionForHR(layout.Draw(IntPtr.Zero, (IntPtr)renderer, 0, 0));
            }
            finally
            {
                ComInterfaceMarshaller<IDWriteTextRenderer>.Free(renderer);
            }
            if (capture.Failure is { } failure)
                throw new InvalidOperationException("DirectWrite glyph capture failed.", failure);
            var placements = GlyphPlacement.Build(capture.Runs, clusters, text.Length);
            float advance = 0;
            foreach (var cluster in clusters)
                advance += cluster.Advance;
            Func<ShapedText>? regular = null;
            if (weight > 400 && capture.Runs.Exists(run => run.IsStroked))
            {
                TextCluster[] copy = clusters.ToArray();
                regular = () =>
                    Shape(text, fontFamily, emSize, (400 << 16) | (fontStyle & (FontStyleBits.PageText | 0xf02)), copy);
            }
            var result = new ShapedText(
                capture.Runs.ToArray(),
                placements,
                metrics.Baseline,
                metrics.Height - metrics.Baseline,
                advance
            )
            {
                ShapeRegular = regular,
            };
            capture.Runs.Clear();
            return result;
        }
        finally
        {
            ComHelper.Release(ref layout);
            ComHelper.Release(ref format);
        }
    }

    // Bits 8 to 11 of the fontStyle bitfield: DWRITE_FONT_STRETCH's 1 to 9, 0 for the normal width.
    internal static int StretchOf(int fontStyle)
    {
        int stretch = (fontStyle >> 8) & 0xf;
        return stretch > 0 ? stretch : (int)DWRITE_FONT_STRETCH.Normal;
    }

    private static void Validate(string text, string family, float size, ReadOnlySpan<TextCluster> clusters)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(family);
        if (family.Length > 256 || !float.IsFinite(size) || size <= 0 || size > 1024)
            throw new ArgumentException("Font metrics exceed the shaping limits.");
        if (text.Length > ShapedText.MaximumTextLength)
            throw new ArgumentException("Text exceeds the shaping limit.", nameof(text));
        int position = 0;
        float advance = 0;
        foreach (var cluster in clusters)
        {
            if (
                cluster.Utf16Start != position
                || cluster.Utf16Length <= 0
                || cluster.Utf16Length > text.Length - position
                || !float.IsFinite(cluster.Advance)
                || cluster.Advance < 0
            )
                throw new ArgumentException("Clusters must cover the text with finite nonnegative advances.", nameof(clusters));
            var remaining = text.AsSpan(position, cluster.Utf16Length);
            while (!remaining.IsEmpty)
            {
                if (
                    Rune.DecodeFromUtf16(remaining, out var rune, out int consumed) != OperationStatus.Done
                    || Rune.IsControl(rune)
                    || rune.Value is 0x2028 or 0x2029
                )
                    throw new ArgumentException("Clusters must contain complete printable Unicode scalars.", nameof(clusters));
                remaining = remaining[consumed..];
            }
            position += cluster.Utf16Length;
            advance += cluster.Advance;
            if (!float.IsFinite(advance) || advance > 16_777_216)
                throw new ArgumentException("Cluster advances exceed the shaping limit.", nameof(clusters));
        }
        if (position != text.Length)
            throw new ArgumentException("Clusters must cover the whole text.", nameof(clusters));
    }
}

internal sealed class GlyphRunData : IDisposable
{
    internal IntPtr FontFace;
    internal bool HasColorGlyphs;
    internal bool IsEmboldened;

    // A colour glyph has no outline to stroke: it is drawn as DirectWrite gives it.
    internal bool IsStroked => IsEmboldened && !HasColorGlyphs;
    internal required float EmSize,
        X,
        Y;
    internal required uint BidiLevel;
    internal required int TextStart;
    internal required ushort[] Indices,
        ClusterMap;
    internal required float[] Advances;
    internal required DWRITE_GLYPH_OFFSET[] Offsets;

    internal GlyphOutlines Outlines { get; } = new();

    public void Dispose()
    {
        var face = Interlocked.Exchange(ref FontFace, IntPtr.Zero);
        if (face != IntPtr.Zero)
            Marshal.Release(face);
        Outlines.Dispose();
    }
}

[GeneratedComClass]
internal sealed partial class GlyphCapture(int textLength) : IDWriteTextRenderer, IDisposable
{
    internal List<GlyphRunData> Runs { get; } = [];
    internal Exception? Failure { get; private set; }
    private int _glyphs;

    public int IsPixelSnappingDisabled(IntPtr context, out int disabled)
    {
        disabled = 1;
        return 0;
    }

    public int GetCurrentTransform(IntPtr context, out DWRITE_MATRIX transform)
    {
        transform = new DWRITE_MATRIX { M11 = 1, M22 = 1 };
        return 0;
    }

    public int GetPixelsPerDip(IntPtr context, out float pixelsPerDip)
    {
        pixelsPerDip = 1;
        return 0;
    }

    public int DrawUnderline(IntPtr context, float x, float y, IntPtr underline, IntPtr effect) => 0;

    public int DrawStrikethrough(IntPtr context, float x, float y, IntPtr strikethrough, IntPtr effect) => 0;

    public int DrawInlineObject(
        IntPtr context,
        float x,
        float y,
        IntPtr inlineObject,
        int sideways,
        int rightToLeft,
        IntPtr effect
    ) => unchecked((int)0x80004001);

    public unsafe int DrawGlyphRun(
        IntPtr context,
        float x,
        float y,
        int measuringMode,
        IntPtr runPointer,
        IntPtr descriptionPointer,
        IntPtr effect
    )
    {
        try
        {
            if (runPointer == IntPtr.Zero || descriptionPointer == IntPtr.Zero)
                throw new InvalidOperationException("Missing glyph description.");
            var run = *(DWRITE_GLYPH_RUN*)runPointer;
            var description = *(DWRITE_GLYPH_RUN_DESCRIPTION*)descriptionPointer;
            if (run.GlyphCount == 0)
                return 0;
            if (
                run.GlyphCount > 16 * textLength + 16 - _glyphs
                || description.TextPosition > textLength
                || description.TextLength > textLength - description.TextPosition
                || Runs.Count > textLength
                || run.IsSideways != 0
                || run.GlyphIndices == null
                || run.GlyphAdvances == null
                || description.ClusterMap == null
            )
                throw new InvalidOperationException("DirectWrite returned an unsupported or oversized glyph run.");
            int count = (int)run.GlyphCount;
            var data = new GlyphRunData
            {
                HasColorGlyphs = HasColorImages(run.FontFace),
                IsEmboldened = HasBoldSimulation(run.FontFace),
                EmSize = run.FontEmSize,
                X = x,
                Y = y,
                BidiLevel = run.BidiLevel,
                TextStart = (int)description.TextPosition,
                Indices = new ReadOnlySpan<ushort>(run.GlyphIndices, count).ToArray(),
                Advances = new ReadOnlySpan<float>(run.GlyphAdvances, count).ToArray(),
                Offsets =
                    run.GlyphOffsets == null
                        ? new DWRITE_GLYPH_OFFSET[count]
                        : new ReadOnlySpan<DWRITE_GLYPH_OFFSET>(run.GlyphOffsets, count).ToArray(),
                ClusterMap = new ReadOnlySpan<ushort>(description.ClusterMap, (int)description.TextLength).ToArray(),
            };
            Runs.Add(data);
            Marshal.AddRef(run.FontFace);
            data.FontFace = run.FontFace;
            _glyphs += count;
            return 0;
        }
        catch (Exception error)
        {
            Failure = error;
            return error.HResult < 0 ? error.HResult : unchecked((int)0x80004005);
        }
    }

    public void Dispose()
    {
        foreach (var run in Runs)
            run.Dispose();
        Runs.Clear();
    }

    private static unsafe bool HasBoldSimulation(IntPtr fontFace)
    {
        // IDWriteFontFace::GetSimulations is slot 6; DWRITE_FONT_SIMULATIONS_BOLD is 1.
        var table = *(void***)fontFace;
        return (((delegate* unmanaged[Stdcall]<IntPtr, int>)table[6])(fontFace) & 1) != 0;
    }

    private static unsafe bool HasColorImages(IntPtr fontFace)
    {
        var iid = new Guid("27F2A904-4EB8-441D-9678-0563F53E3E2F");
        if (Marshal.QueryInterface(fontFace, in iid, out var face4) < 0)
            return true;
        try
        {
            // MSVC places the parameterless GetGlyphImageFormats overload at slot 50.
            var table = *(void***)face4;
            var formats = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)table[50])(face4);
            return formats == 0 || (formats & ~3u) != 0;
        }
        finally
        {
            Marshal.Release(face4);
        }
    }
}
