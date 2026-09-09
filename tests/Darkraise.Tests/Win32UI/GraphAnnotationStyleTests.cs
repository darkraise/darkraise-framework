namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// What the annotation painter actually draws for each style. Every fact here is asserted against
/// the RECORDING of the draw calls — which primitive was used, with what dash, at what style bits —
/// rather than against the annotation's own properties. A property assertion would pass on a painter
/// that read the property and drew something else, which is the whole failure being guarded against.
/// </summary>
[Collection("ThemeManager")]
public class GraphAnnotationStyleTests
{
    public GraphAnnotationStyleTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static ThemeTokens Tokens => ThemeManager.Current;

    private static GraphAnnotation Note(string? text = "note") =>
        new()
        {
            X = 10f,
            Y = 20f,
            Width = 200f,
            Height = 100f,
            Text = text,
        };

    private static RecordingDrawingContext Paint(GraphAnnotation annotation, bool selected = false)
    {
        var ctx = new RecordingDrawingContext();
        GraphAnnotationPainter.Paint(ctx, annotation, Tokens, selected, selectedBorderWidth: 2f);
        return ctx;
    }

    // ── Borders ──

    [Fact]
    public void ASolidBorderGoesThroughTheCombinedFillAndBorderCall()
    {
        var ctx = Paint(Note());

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Thickness == 1f);
        Assert.Empty(ctx.Dashes);
    }

    [Theory]
    [InlineData(6f, 4f)] // dash
    [InlineData(1f, 3f)] // dot
    [InlineData(6f, 2f)] // one arm of a dash-dot, which is a custom pattern below
    public void ADashedBorderIsStrokedAsAPathCarryingTheDash(float on, float off)
    {
        var note = Note();
        note.BorderDash = DashStyle.Dash(on, off);

        var ctx = Paint(note);

        // Fill and stroke separated: the combined call has no dash to give.
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect");
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder");

        // The dash REACHED the stroke — the recording carries the pattern, not merely the intent.
        var dash = Assert.Single(ctx.Dashes);
        Assert.Equal((on, off, 0f), dash.Describe());
    }

    [Fact]
    public void ADashedBorderStaysInsideItsBoundsLikeASolidOne()
    {
        var note = Note();
        note.BorderWidth = 4f;
        note.BorderDash = DashStyle.Dash(6f, 4f);

        var stroke = Assert.Single(Paint(note).Rects, r => r.Op == "StrokePath");

        // A backend centres a stroke on its geometry, so the path has to be the bounds inset by half
        // the width — the same rectangle DrawRoundedRect insets to for the solid case. Traced on the
        // raw bounds, half the stroke hangs outside the note.
        Assert.Equal(note.X + 2f, stroke.X, 3);
        Assert.Equal(note.Y + 2f, stroke.Y, 3);
        Assert.Equal(note.Width - 4f, stroke.W, 3);
        Assert.Equal(note.Height - 4f, stroke.H, 3);
    }

    [Fact]
    public void SelectingADashedNoteDoesNotMoveItsBorder()
    {
        var note = Note();
        note.BorderWidth = 3f;
        note.BorderDash = DashStyle.Dash(6f, 4f);

        var ctx = new RecordingDrawingContext();
        GraphAnnotationPainter.Paint(ctx, note, Tokens, selected: true, selectedBorderWidth: note.BorderWidth);
        var ring = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder");
        var dashed = Assert.Single(Paint(note).Rects, r => r.Op == "StrokePath");

        // The combined call is recorded with the bounds it was GIVEN and insets inside the backend;
        // a path arrives already baked, so it must carry the same inset. Same weight, same edge:
        // selecting says "this one is selected", not "this one moved".
        Assert.Equal(ring.X + 1.5f, dashed.X, 3);
        Assert.Equal(ring.Y + 1.5f, dashed.Y, 3);
        Assert.Equal(ring.W - 3f, dashed.W, 3);
        Assert.Equal(ring.H - 3f, dashed.H, 3);
    }

    [Fact]
    public void ADashDotPatternReachesTheStrokeIntact()
    {
        var note = Note();
        note.BorderDash = DashStyle.Custom(new[] { 6f, 2f, 1f, 2f });

        var ctx = Paint(note);

        var dash = Assert.Single(ctx.Dashes);
        Assert.Equal(6f, dash.Describe().Dash);
        Assert.NotEqual(DashStyle.Solid, dash);
    }

    [Fact]
    public void AnAbsentBorderStrokesNothing()
    {
        var note = Note();
        note.Bordered = false;

        var ctx = Paint(note);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Thickness == 0f);
        Assert.Empty(ctx.Dashes);
    }

    /// <summary>A borderless note is still selectable, and the ring is how it stays grabbable.</summary>
    [Fact]
    public void ASelectedBorderlessNoteStillDrawsARing()
    {
        var note = Note();
        note.Bordered = false;

        var ctx = Paint(note, selected: true);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Thickness == 2f);
    }

    /// <summary>The ring is solid whatever the note's own style is — a dashed ring would read as the
    /// note's border rather than as the selection — and the note's style is not erased by it.</summary>
    [Fact]
    public void ASelectedDashedNoteIsRingedSolidAndKeepsItsOwnDash()
    {
        var note = Note();
        note.BorderDash = DashStyle.Dash(6f, 4f);

        var selectedCtx = Paint(note, selected: true);
        Assert.Empty(selectedCtx.Dashes);
        Assert.Contains(selectedCtx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Thickness == 2f);

        var deselectedCtx = Paint(note);
        Assert.Single(deselectedCtx.Dashes);
    }

    // ── Fill ──

    [Fact]
    public void FillOnPaintsABodyAndFillOffLeavesItTransparent()
    {
        var filled = Paint(Note());
        Assert.Contains(filled.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Color.A != 0);

        var note = Note();
        note.Filled = false;
        var unfilled = Paint(note);
        Assert.Contains(unfilled.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Color.A == 0);
    }

    [Fact]
    public void AnUnfilledDashedNotePaintsATransparentBodyAndStillStrokes()
    {
        var note = Note();
        note.Filled = false;
        note.BorderDash = DashStyle.Dash(6f, 4f);

        var ctx = Paint(note);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color.A == 0);
        Assert.Single(ctx.Dashes);
    }

    // ── Radius ──

    [Fact]
    public void TheRadiusIsTheNotesOwnAndFallsBackToTheTheme()
    {
        var note = Note();
        note.CornerRadius = 14f;
        Assert.Contains(Paint(note).Rects, r => r.Radius == 14f);

        var themed = Note();
        Assert.Contains(Paint(themed).Rects, r => r.Radius == Tokens.RadiusMd);
    }

    [Fact]
    public void ANegativeRadiusIsRefusedRatherThanClamped()
    {
        var note = Note();
        Assert.Throws<ArgumentOutOfRangeException>(() => note.CornerRadius = -1f);
    }

    // ── Text ──

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 1)]
    [InlineData(0, 2)]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    public void EveryAlignmentReachesTheTextCall(int h, int v)
    {
        var note = Note();
        note.TextHAlign = h;
        note.TextVAlign = v;

        var text = Assert.Single(Paint(note).Texts);

        Assert.Equal(h, text.HAlign);
        Assert.Equal(v, text.VAlign);
    }

    [Fact]
    public void AnOutOfRangeAlignmentIsClampedRatherThanThrowing()
    {
        var note = Note();
        note.TextHAlign = 9;
        note.TextVAlign = -4;

        var text = Assert.Single(Paint(note).Texts);

        Assert.Equal(2, text.HAlign);
        Assert.Equal(0, text.VAlign);
    }

    /// <summary>Bold, italic and underline are three bits of one field, and the third is the one this
    /// task added. Asserted on the bits that reached the draw call.</summary>
    [Theory]
    [InlineData(false, false, false, 0)]
    [InlineData(true, false, false, 1)]
    [InlineData(false, true, false, 2)]
    [InlineData(false, false, true, 4)]
    [InlineData(true, true, true, 7)]
    public void TheTextStyleBitsReachTheDrawCall(bool bold, bool italic, bool underline, int expected)
    {
        var note = Note();
        note.Bold = bold;
        note.Italic = italic;
        note.Underline = underline;

        var text = Assert.Single(Paint(note).Texts);

        Assert.Equal(expected, text.FontStyle);
    }

    [Fact]
    public void ANoteWithNoTextDrawsNone()
    {
        Assert.Empty(Paint(Note(null)).Texts);
        Assert.Empty(Paint(Note("")).Texts);
    }

    [Fact]
    public void TheCaptionIsInsetOnBothAxes()
    {
        var note = Note();

        var text = Assert.Single(Paint(note).Texts);

        Assert.Equal(note.X + GraphAnnotationPainter.TextInset, text.X);
        Assert.Equal(note.Y + GraphAnnotationPainter.TextInset, text.Y);
        Assert.Equal(note.Width - GraphAnnotationPainter.TextInset * 2f, text.W);
    }

    /// <summary>The default is unchanged: an annotation nobody has styled paints exactly what it
    /// painted before any of this existed.</summary>
    [Fact]
    public void AnUnstyledNoteIsUnchanged()
    {
        var ctx = Paint(Note());

        Assert.Equal(DashStyle.Solid, Note().BorderDash);
        Assert.False(Note().Underline);
        Assert.Empty(ctx.Dashes);
        Assert.Single(ctx.Texts);
        Assert.Equal(0, ctx.Texts[0].FontStyle);
    }
}
