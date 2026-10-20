namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics;

/// <summary>The checkerboard's per-square fill: what every context that cannot tile a pattern draws.</summary>
public class CheckerboardFillTests
{
    private static readonly Color Base = new(0x20, 0x40, 0x60);
    private static readonly Color Alternate = new(0xC0, 0x80, 0x40);

    private static IEnumerable<(float X, float Y, float W, float H, Color Color)> Fills(RecordingDrawingContext recorder) =>
        recorder.Rects.Select(r => (r.X, r.Y, r.W, r.H, r.Color));

    [Fact]
    public void TheDefault_FillsTheBase_ThenEverySquareWhoseRowAndColumnAgreeInParity_ClippedToTheRectangle()
    {
        var recorder = new RecordingDrawingContext();
        IDrawingContext ctx = recorder;

        ctx.FillCheckerboard(10, 20, 30, 12, 0, 0, 8, Base, Alternate);

        var expected = new (float X, float Y, float W, float H, Color Color)[]
        {
            (10f, 20f, 30f, 12f, Base),
            (16f, 20f, 8f, 4f, Alternate),
            (32f, 20f, 8f, 4f, Alternate),
            (10f, 24f, 6f, 8f, Alternate),
            (24f, 24f, 8f, 8f, Alternate),
        };
        Assert.Equal(expected, Fills(recorder));
    }

    [Fact]
    public void TheSquaresAreAnchoredAtTheOrigin_NotAtTheRectangle()
    {
        var recorder = new RecordingDrawingContext();
        IDrawingContext ctx = recorder;

        ctx.FillCheckerboard(0, 0, 8, 4, 2, 0, 4, Base, Alternate);

        // Column -1 covers [-2, 2) and column 1 covers [6, 10): both odd on row 0, so only column 0, [2, 6), is filled.
        var expected = new (float X, float Y, float W, float H, Color Color)[]
        {
            (0f, 0f, 8f, 4f, Base),
            (2f, 0f, 4f, 4f, Alternate),
        };
        Assert.Equal(expected, Fills(recorder));
    }

    [Fact]
    public void AnEmptyRectangle_PaintsNothing()
    {
        var recorder = new RecordingDrawingContext();
        IDrawingContext ctx = recorder;

        ctx.FillCheckerboard(0, 0, 0, 10, 0, 0, 4, Base, Alternate);

        Assert.Empty(recorder.Rects);
    }
}
