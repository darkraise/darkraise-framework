namespace Darkraise.Win32UI.Graphics;

using Darkraise.Layout.Text;
using Darkraise.Win32UI.Graphics.Direct2D;

public sealed class ShapedText : IDisposable
{
    private ShapedText? _regular;
    private GlyphDrawBatch[]? _regularBatches;
    private (float Left, float Top, float Right, float Bottom)? _ink;

    internal ShapedText(GlyphRunData[] runs, GlyphPlacement[] placements, float ascent, float descent, float advance)
    {
        Runs = runs;
        Placements = placements;
        DrawBatches = GlyphDrawBatch.Build(runs, placements);
        HasColorGlyphs = Array.Exists(runs, static run => run.HasColorGlyphs);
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

    internal static ShapedText Create(
        string text,
        string fontFamily,
        float emSize,
        int fontStyle,
        ReadOnlySpan<TextCluster> clusters,
        TextRunContext? context
    ) => DirectWriteShaper.Shape(text, fontFamily, emSize, fontStyle, clusters, context);

    public const int MaximumTextLength = 4096;
    public float Ascent { get; }
    public float Descent { get; }
    public float Advance { get; }
    public bool IsDisposed { get; private set; }
    internal GlyphRunData[] Runs { get; }
    internal GlyphPlacement[] Placements { get; }
    internal GlyphDrawBatch[] DrawBatches { get; }

    // Whether a colour font, such as an emoji font, draws any of the text.
    internal bool HasColorGlyphs { get; }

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

    // Whether a translucent colour is applied to the finished text: the second pass and the bold stroke cover the fill's edge,
    // and a colour font's glyphs do not follow the text's opacity everywhere.
    internal bool IsGrouped(Color color) =>
        color.A is > 0 and < 255 && (EdgeLift(color) > 0 || ShapeRegular is not null || HasColorGlyphs);

    // The box the glyphs paint in, from the start of the baseline. The outlines are not known here: marks set apart from their
    // letter are followed, and half a line on every side is left for slants and swashes.
    internal (float Left, float Top, float Right, float Bottom) Ink => _ink ??= MeasureInk();

    private (float Left, float Top, float Right, float Bottom) MeasureInk()
    {
        float right = Advance;
        float aside = 0;
        float above = 0;
        float below = 0;
        foreach (var placement in Placements)
        {
            var run = Runs[placement.RunIndex];
            float width = placement.BaselineX - placement.NaturalLeft;
            for (int i = placement.GlyphStart; i < placement.GlyphStart + placement.GlyphCount; i++)
            {
                width += run.Advances[i];
                aside = Math.Max(aside, Math.Abs(run.Offsets[i].AdvanceOffset));
                above = Math.Max(above, run.Offsets[i].AscenderOffset);
                below = Math.Max(below, -run.Offsets[i].AscenderOffset);
            }
            right = Math.Max(right, placement.DestinationX + width * placement.ScaleX);
        }
        float margin = (Ascent + Descent) / 2;
        return (-aside - margin, -Ascent - above - margin, right + aside + margin, Descent + below + margin);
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
