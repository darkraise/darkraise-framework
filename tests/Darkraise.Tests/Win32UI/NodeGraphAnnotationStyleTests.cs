namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// P5. The annotation painter hard-coded every attribute but fill and stroke, so a `.svr` note's
/// font, size, weight, caption colour, border weight and text position had nowhere to land. These
/// pin each knob at the DRAW, not at the property: a property that no paint reads is a knob that
/// does nothing.
/// </summary>
[Collection("ThemeManager")]
public class NodeGraphAnnotationStyleTests
{
    // Every test here resolves a token, and ThemeManager.Current throws until Initialize runs. The
    // sibling annotation and JSON suites do the same in their own constructors; relying on one of
    // them to have run first makes the class pass under a broad filter and fail when run alone.
    public NodeGraphAnnotationStyleTests() => ThemeManager.Initialize();

    private static (RecordingDrawingContext Ctx, ThemeTokens Tokens) Paint(GraphAnnotation annotation, bool selected = false)
    {
        var ctx = new RecordingDrawingContext();
        var tokens = ThemeManager.Current;
        GraphAnnotationPainter.Paint(ctx, annotation, tokens, selected, selectedBorderWidth: 2f);
        return (ctx, tokens);
    }

    private static GraphAnnotation Note(string? text = "Note", string id = "n1") =>
        new()
        {
            Id = id,
            X = 10f,
            Y = 20f,
            Width = 200f,
            Height = 80f,
            Text = text,
        };

    [Fact]
    public void AnUnsetKnobTakesTheThemeValue()
    {
        var (ctx, tokens) = Paint(Note());

        var body = Assert.Single(ctx.Rects);
        Assert.Equal(tokens.RadiusMd, body.Radius);
        Assert.Equal(tokens.SurfaceRaised, body.Color);
        Assert.Equal(tokens.Border, body.BorderColor);
        Assert.Equal(1f, body.Thickness);

        var caption = Assert.Single(ctx.Texts);
        Assert.Equal(tokens.FontFamily, caption.FontFamily);
        Assert.Equal(tokens.FontSizeCaption, caption.FontSize);
        Assert.Equal(tokens.ForegroundMuted, caption.Color);
        Assert.Equal(0, caption.FontStyle);
        Assert.Equal(0, caption.HAlign);
        Assert.Equal(0, caption.VAlign);
    }

    [Fact]
    public void EveryCaptionKnobReachesTheDrawnText()
    {
        var note = Note();
        note.FontFamily = "Space Ranger Expanded";
        note.FontSize = 14f;
        note.TextColor = Color.FromArgb(0xFF, 0x00, 0x00);
        note.Bold = true;
        note.Italic = true;
        note.TextHAlign = 2;
        note.TextVAlign = 1;

        var (ctx, _) = Paint(note);

        var caption = Assert.Single(ctx.Texts);
        Assert.Equal("Space Ranger Expanded", caption.FontFamily);
        Assert.Equal(14f, caption.FontSize);
        Assert.Equal(Color.FromArgb(0xFF, 0x00, 0x00), caption.Color);
        // fontStyle is a bitfield: bit 0 bold, bit 1 italic.
        Assert.Equal(3, caption.FontStyle);
        Assert.Equal(2, caption.HAlign);
        Assert.Equal(1, caption.VAlign);
    }

    [Fact]
    public void BorderWidthAndCornerRadiusReachTheDrawnBody()
    {
        var note = Note();
        note.BorderWidth = 4f;
        note.CornerRadius = 0f;

        var (ctx, _) = Paint(note);

        var body = Assert.Single(ctx.Rects);
        Assert.Equal(4f, body.Thickness);
        Assert.Equal(0f, body.Radius);
    }

    [Fact]
    public void AnUnborderedNoteDrawsNoBorder()
    {
        var note = Note();
        note.BorderWidth = 3f;
        note.Bordered = false;

        var (ctx, _) = Paint(note);

        Assert.Equal(0f, Assert.Single(ctx.Rects).Thickness);
    }

    [Fact]
    public void AnUnborderedNoteStillDrawsTheSelectionRing()
    {
        var note = Note();
        note.Bordered = false;

        var (ctx, tokens) = Paint(note, selected: true);

        // The ring is how a borderless note stays grabbable, so selection overrides Bordered.
        var body = Assert.Single(ctx.Rects);
        Assert.Equal(2f, body.Thickness);
        Assert.Equal(tokens.Primary.Base, body.BorderColor);
    }

    [Fact]
    public void AnUnfilledNoteDrawsATransparentBody()
    {
        var note = Note();
        note.Fill = Color.FromArgb(0x10, 0x20, 0x30);
        note.Filled = false;

        var (ctx, _) = Paint(note);

        Assert.Equal(Color.Transparent, Assert.Single(ctx.Rects).Color);
    }

    [Fact]
    public void ANoteWithNoTextDrawsNoCaption()
    {
        var (ctx, _) = Paint(Note(text: null));

        Assert.Empty(ctx.Texts);
        // Paired positive: the body is still painted, so "no caption" is not "nothing painted".
        Assert.Single(ctx.Rects);
    }

    [Fact]
    public void EveryStylingKnobSurvivesAJsonRoundTrip()
    {
        var source = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        source.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 800, 600));
        var note = Note();
        note.TextColor = Color.FromArgb(0x11, 0x22, 0x33);
        note.FontFamily = "Space Ranger Expanded";
        note.FontSize = 14f;
        note.CornerRadius = 3f;
        note.Bold = true;
        note.Italic = true;
        note.TextHAlign = 2;
        note.TextVAlign = 1;
        note.BorderWidth = 4f;
        note.Filled = false;
        note.Bordered = false;
        source.Annotations.Add(note);

        var loaded = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        loaded.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 800, 600));
        loaded.LoadJson(source.ToJson());

        var back = Assert.Single(loaded.Annotations);
        Assert.Equal(Color.FromArgb(0x11, 0x22, 0x33), back.TextColor);
        Assert.Equal("Space Ranger Expanded", back.FontFamily);
        Assert.Equal(14f, back.FontSize);
        Assert.Equal(3f, back.CornerRadius);
        Assert.True(back.Bold);
        Assert.True(back.Italic);
        Assert.Equal(2, back.TextHAlign);
        Assert.Equal(1, back.TextVAlign);
        Assert.Equal(4f, back.BorderWidth);
        Assert.False(back.Filled);
        Assert.False(back.Bordered);
    }

    [Fact]
    public void AnUnsetKnobStaysUnsetAcrossAJsonRoundTrip()
    {
        var source = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        source.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 800, 600));
        var note = Note();
        source.Annotations.Add(note);

        var loaded = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        loaded.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 800, 600));
        loaded.LoadJson(source.ToJson());

        // The paired positive for the round trip above: an unset nullable must come back NULL, not
        // as a hard-coded copy of whatever theme was current when it was written. A writer that
        // always emitted these would pass the round-trip test and freeze the theme into the file.
        var back = Assert.Single(loaded.Annotations);
        Assert.Null(back.TextColor);
        Assert.Null(back.FontFamily);
        Assert.Null(back.FontSize);
        Assert.Null(back.CornerRadius);
        Assert.False(back.Bold);
        Assert.False(back.Italic);
    }

    /// <summary>
    /// The caption's grab band is derived from where the caption is actually drawn, and a note can
    /// now set its own font size — so the band has to follow it. Computed from
    /// <c>Tokens.FontSizeCaption</c> alone, a note with a larger caption would draw text outside the
    /// band that grabs it, which is the drift the band's own summary promises cannot happen.
    /// </summary>
    [Fact]
    public void TheCaptionGrabBandFollowsTheNotesOwnFontSize()
    {
        var tokens = ThemeManager.Current;
        // A y just below the default band, and comfortably inside a band sized for a 40pt caption.
        float justBelowTheDefaultBand = GraphAnnotationPainter.TextInset * 2f + tokens.FontSizeCaption + 6f;

        var small = NodeGraphAnnotationTests.EmptyGraph();
        small.Annotations.Add(NodeGraphAnnotationTests.Annotation("group", 0f, 0f, 400f, 300f));
        Assert.Null(small.AnnotationAt(200f, justBelowTheDefaultBand));

        var large = NodeGraphAnnotationTests.EmptyGraph();
        var big = NodeGraphAnnotationTests.Annotation("group", 0f, 0f, 400f, 300f);
        big.FontSize = 40f;
        large.Annotations.Add(big);
        Assert.NotNull(large.AnnotationAt(200f, justBelowTheDefaultBand));
    }

    [Fact]
    public void AlignmentIsClampedRatherThanThrown()
    {
        var note = Note();
        note.TextHAlign = 9;
        note.TextVAlign = -4;

        Assert.Equal(2, note.TextHAlign);
        Assert.Equal(0, note.TextVAlign);
    }

    [Fact]
    public void ANonPositiveFontSizeThrows()
    {
        var note = Note();

        Assert.Throws<ArgumentOutOfRangeException>(() => note.FontSize = 0f);
        Assert.Throws<ArgumentOutOfRangeException>(() => note.FontSize = -1f);
        // Paired positive: a real size is accepted, so the guard is a range check and not a refusal.
        note.FontSize = 9f;
        Assert.Equal(9f, note.FontSize);
    }

    [Fact]
    public void ANegativeBorderWidthOrCornerRadiusThrows()
    {
        var note = Note();

        Assert.Throws<ArgumentOutOfRangeException>(() => note.BorderWidth = -1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => note.CornerRadius = -1f);
        // Zero is a legitimate value for both and must not throw.
        note.BorderWidth = 0f;
        note.CornerRadius = 0f;
        Assert.Equal(0f, note.BorderWidth);
        Assert.Equal(0f, note.CornerRadius);
    }
}
