namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Graphics.Direct2D;

public sealed class ShapedText : IDisposable
{
    private ShapedText? _regular;
    private GlyphOutlines? _outlines;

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

    // Set when DirectWrite emboldened a regular face because the family has no bold one.
    internal Func<ShapedText>? ShapeRegular { get; init; }

    // The same text in the regular face, shaped on first use; null when no run is emboldened.
    internal ShapedText? Regular => ShapeRegular is null ? null : _regular ??= ShapeRegular();

    internal GlyphOutlines Outlines => _outlines ??= new GlyphOutlines(DrawBatches.Length);

    // The stroke Skia adds around an emboldened glyph: 1/24 em up to 9 px, falling to 1/32 em from 36 px.
    internal static float SyntheticBoldWidth(float emSize) =>
        emSize * float.Lerp(1 / 24f, 1 / 32f, Math.Clamp((emSize - 9) / 27, 0, 1));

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
        _outlines?.Dispose();
        foreach (var run in Runs)
            run.Dispose();
    }
}
