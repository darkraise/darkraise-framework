namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Graphics.Direct2D;

public sealed class ShapedText : IDisposable
{
    private ShapedText? _regular;
    private GlyphDrawBatch[]? _regularBatches;

    internal ShapedText(GlyphRunData[] runs, GlyphPlacement[] placements, float ascent, float descent, float advance)
    {
        Runs = runs;
        Placements = placements;
        DrawBatches = GlyphDrawBatch.Build(runs, placements);
        Ascent = ascent;
        Descent = descent;
        Advance = advance;
    }

    public static ShapedText Create(
        string text,
        string fontFamily,
        float emSize,
        int fontStyle,
        ReadOnlySpan<TextCluster> clusters
    ) => DirectWriteShaper.Shape(text, fontFamily, emSize, fontStyle, clusters);

    public const int MaximumTextLength = 4096;
    public float Ascent { get; }
    public float Descent { get; }
    public float Advance { get; }
    public bool IsDisposed { get; private set; }
    internal GlyphRunData[] Runs { get; }
    internal GlyphPlacement[] Placements { get; }
    internal GlyphDrawBatch[] DrawBatches { get; }

    // Set when DirectWrite emboldened a regular face, in some run, because its family has no bold one.
    internal Func<ShapedText>? ShapeRegular { get; init; }

    // The same text in the regular face, shaped on first use; null when no run is stroked.
    internal ShapedText? Regular => ShapeRegular is null ? null : _regular ??= ShapeRegular();

    // The regular text's batches, split where the stroking starts or stops: its one run can span several of this text's.
    internal GlyphDrawBatch[] RegularBatches =>
        Regular is { } regular ? _regularBatches ??= GlyphDrawBatch.Build(regular.Runs, regular.Placements, StrokesAt) : [];

    // Whether the character at an index is drawn by stroking its regular outline.
    internal bool StrokesAt(int textIndex)
    {
        foreach (GlyphRunData run in Runs)
            if (textIndex >= run.TextStart && textIndex < run.TextStart + run.ClusterMap.Length)
                return run.IsStroked;
        return false;
    }

    // The stroke Skia adds around an emboldened glyph: 1/24 em up to 9 px, falling to 1/32 em from 36 px.
    internal static float SyntheticBoldWidth(float emSize) =>
        emSize * float.Lerp(1 / 24f, 1 / 32f, Math.Clamp((emSize - 9) / 27, 0, 1));

    // Browsers put a text's coverage through a gamma table chosen by its luminance, which fills the edges of light text.
    // Drawing it a second time at opacity k turns a coverage a into a + k·a·(1 − a), close to that table; the table's
    // slight thinning of dark text is left out, since drawing again cannot take coverage away.
    internal static float EdgeLift(Color color)
    {
        float luminance = (0.2126f * color.R + 0.7152f * color.G + 0.0722f * color.B) / 255;
        return Math.Clamp(1.65f * (luminance - 0.43f), 0, 1);
    }

    public static long ReservationBytes(int utf16Length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(utf16Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(utf16Length, MaximumTextLength);
        return 65536L + utf16Length * 2048L;
    }

    public void Dispose()
    {
        if (IsDisposed)
            return;
        IsDisposed = true;
        _regular?.Dispose();
        foreach (var run in Runs)
            run.Dispose();
    }
}
