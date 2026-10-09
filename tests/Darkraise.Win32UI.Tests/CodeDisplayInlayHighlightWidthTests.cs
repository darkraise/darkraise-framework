namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.InlayHints;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Find-match and occurrence highlights must reflow around inlay-hint chips the way the selection fill
/// already does: a chip rendered INSIDE a highlighted span pushes the span's tail right, so the span has
/// to grow by the chip's pixels or the highlight stops short of the text it marks.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayInlayHighlightWidthTests
{
    public CodeDisplayInlayHighlightWidthTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    // "abcd abcd": two 4-char spans, the second at raw columns [5,9).
    private static CodeDisplay Editor() =>
        new()
        {
            Code = "abcd abcd",
            Width = 600,
            Height = 400,
        };

    private sealed class HintAt(int column) : IInlayHintProvider
    {
        public IEnumerable<InlayHint> GetInlayHints(InlayHintContext context)
        {
            yield return new InlayHint
            {
                Line = 0,
                Column = column,
                Text = ": int",
            };
        }
    }

    private static RecordingDrawingContext Render(CodeDisplay cd)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, ctx, cd.Width, cd.Height);
        return ctx;
    }

    private static IEnumerable<float> FillWidths(RecordingDrawingContext ctx, Color fill) =>
        ctx.Rects.Where(r => r.Op == "FillRectangle" && r.Color == fill).OrderBy(r => r.X).Select(r => r.W);

    /// <summary>The non-current find match — the only <c>HighlightFill</c> rect in the frame.</summary>
    private static float NonCurrentMatchWidth(CodeDisplay cd) =>
        Assert.Single(FillWidths(Render(cd), ThemeManager.Current.HighlightFill));

    /// <summary>The SECOND occurrence highlight (occurrences paint <c>Surface3</c>, left to right).</summary>
    private static float SecondOccurrenceWidth(CodeDisplay cd) =>
        FillWidths(Render(cd), ThemeManager.Current.Surface3).ElementAt(1);

    [Fact]
    public void FindMatch_ContainingAnInlayChip_GrowsByTheChipWidth()
    {
        var plain = Editor();
        plain.Find("abcd"); // match 0 is current; match 1 at [5,9) carries the plain HighlightFill
        float baseline = NonCurrentMatchWidth(plain);

        var hinted = Editor();
        hinted.AddInlayHintProvider(new HintAt(7)); // chip sits INSIDE the second match
        hinted.Find("abcd");

        Assert.True(
            NonCurrentMatchWidth(hinted) > baseline,
            "a find match wrapping an inlay chip must widen to cover the chip's reserved pixels"
        );
    }

    [Fact]
    public void FindMatch_WithAnInlayChipOutsideTheSpan_KeepsItsWidth()
    {
        var plain = Editor();
        plain.Find("abcd");
        float baseline = NonCurrentMatchWidth(plain);

        var hinted = Editor();
        hinted.AddInlayHintProvider(new HintAt(5)); // chip abuts the span's start — shifts it, never widens it
        hinted.Find("abcd");

        Assert.Equal(baseline, NonCurrentMatchWidth(hinted));
    }

    [Fact]
    public void Occurrence_ContainingAnInlayChip_GrowsByTheChipWidth()
    {
        // Caret (0,0) sits on "abcd" → both spans highlight as occurrences. Painting is focus-gated.
        var plain = Editor();
        plain.IsFocused = true;
        float baseline = SecondOccurrenceWidth(plain);

        var hinted = Editor();
        hinted.IsFocused = true;
        hinted.AddInlayHintProvider(new HintAt(7)); // chip sits INSIDE the second occurrence

        Assert.True(
            SecondOccurrenceWidth(hinted) > baseline,
            "an occurrence highlight wrapping an inlay chip must widen to cover the chip's reserved pixels"
        );
    }
}
