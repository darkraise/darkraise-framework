namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Graphics.Direct2D;

public sealed class ShapedText : IDisposable
{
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
        foreach (var run in Runs)
            run.Dispose();
    }
}
