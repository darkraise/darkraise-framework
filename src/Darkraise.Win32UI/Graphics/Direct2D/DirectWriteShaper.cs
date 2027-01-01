namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;
using Darkraise.Layout.Text;

internal static class DirectWriteShaper
{
    public static ShapedText Shape(
        string text,
        string fontFamily,
        float emSize,
        int fontStyle,
        ReadOnlySpan<TextCluster> clusters,
        TextRunContext? context = null
    )
    {
        Validate(text, fontFamily, emSize, clusters);
        return Shape(
            text,
            fontFamily,
            emSize,
            fontStyle,
            clusters,
            context,
            context is null ? null : DirectedText.Of(text, context)
        );
    }

    private static unsafe ShapedText Shape(
        string text,
        string fontFamily,
        float emSize,
        int fontStyle,
        ReadOnlySpan<TextCluster> clusters,
        TextRunContext? context,
        DirectedText? directed
    )
    {
        string set = directed?.Text ?? text;
        IDWriteTextFormat? format = null;
        IDWriteTextLayout? layout = null;
        using var capture = new GlyphCapture(set.Length);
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
                factory.CreateTextLayout(set, (uint)set.Length, format, 16_777_216, 16_777_216, out layout)
            );
            EmojiSequences.UseEmojiFont(layout, set);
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
            if (directed is { } around)
            {
                if (around.Separated(DirectedText.ClusterStarts(capture.Runs, set.Length)) is { } separated)
                    return Shape(text, fontFamily, emSize, fontStyle, clusters, context, separated);
                capture.Keep(around.Start, around.Length);
            }
            bool isRightToLeft = context is { IsRightToLeft: true };
            var placements = GlyphPlacement.Build(capture.Runs, clusters, text.Length, isRightToLeft);
            float advance = 0;
            foreach (var cluster in clusters)
                advance += cluster.Advance;
            Func<ShapedText>? regular = null;
            if (weight > 400 && capture.Runs.Exists(run => run.IsStroked))
            {
                TextCluster[] copy = clusters.ToArray();
                regular = () =>
                    Shape(text, fontFamily, emSize, (400 << 16) | (fontStyle & (FontStyleBits.PageText | 0xf02)), copy, context);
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

    // The glyphs for a part of the text, which then begins at 0, or null when the run has none of it. They come in the order they
    // are seen: a glyph run has its glyphs in the order of the text and, at an odd level, its origin at its right edge (dwrite.h:
    // DWRITE_GLYPH_RUN, IDWriteFontFace::GetGlyphRunOutline), with positive offsets to the left (DWRITE_GLYPH_OFFSET). From left to
    // right, glyphs that lie side by side are drawn in one call, and a wider advance leaves its gap at a glyph's right.
    internal GlyphRunData? Part(int start, int length)
    {
        int first = Math.Max(0, start - TextStart);
        int last = Math.Min(ClusterMap.Length, start + length - TextStart);
        if (first >= last)
            return null;
        int from = ClusterMap[first];
        int to = Indices.Length;
        for (int i = last; i < ClusterMap.Length && to == Indices.Length; i++)
            if (ClusterMap[i] > ClusterMap[last - 1])
                to = ClusterMap[i];
        if (from > to || to > Indices.Length || Advances.Length != Indices.Length || Offsets.Length != Indices.Length)
            throw new InvalidOperationException("Glyph cluster index is out of range.");
        bool turns = (BidiLevel & 1) != 0;
        float x = X;
        for (int i = 0; i < (turns ? to : from); i++)
            x += turns ? -Advances[i] : Advances[i];
        ushort[] indices = Indices[from..to];
        float[] advances = Advances[from..to];
        DWRITE_GLYPH_OFFSET[] offsets = Offsets[from..to];
        ushort[] clusterMap = ClusterMap[first..last];
        for (int i = 0; i < clusterMap.Length; i++)
            clusterMap[i] -= (ushort)from;
        if (turns)
        {
            Turn(clusterMap, indices.Length);
            Array.Reverse(indices);
            Array.Reverse(advances);
            Array.Reverse(offsets);
            foreach (ref DWRITE_GLYPH_OFFSET offset in offsets.AsSpan())
                offset.AdvanceOffset = -offset.AdvanceOffset;
        }
        return new GlyphRunData
        {
            HasColorGlyphs = HasColorGlyphs,
            IsEmboldened = IsEmboldened,
            EmSize = EmSize,
            X = x,
            Y = Y,
            BidiLevel = BidiLevel & ~1u,
            TextStart = TextStart + first - start,
            Indices = indices,
            Advances = advances,
            Offsets = offsets,
            ClusterMap = clusterMap,
        };
    }

    // The first glyph of each cluster once the glyphs are in the opposite order: the one that was its last.
    private static void Turn(ushort[] clusterMap, int glyphs)
    {
        int end = glyphs;
        for (int i = clusterMap.Length - 1; i >= 0; )
        {
            int glyph = clusterMap[i];
            for (; i >= 0 && clusterMap[i] == glyph; i--)
                clusterMap[i] = (ushort)(glyphs - end);
            end = glyph;
        }
    }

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

    // Lets go of the glyphs of all text but a part.
    internal void Keep(int start, int length)
    {
        for (int i = Runs.Count - 1; i >= 0; i--)
        {
            GlyphRunData run = Runs[i];
            if (run.Part(start, length) is not { } part)
            {
                run.Dispose();
                Runs.RemoveAt(i);
                continue;
            }
            Runs[i] = part;
            part.FontFace = Interlocked.Exchange(ref run.FontFace, IntPtr.Zero);
            run.Dispose();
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
