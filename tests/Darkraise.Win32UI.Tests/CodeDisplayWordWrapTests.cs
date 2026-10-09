namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Word wrap: a long line splits into multiple visual rows at the wrap column (word boundaries, with a hard
/// break for over-long words). The actual wrap width is viewport-derived, so tests pin it via DebugForceWrap.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayWordWrapTests
{
    private const int Down = 0x28;

    public CodeDisplayWordWrapTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    [Fact]
    public void Wrap_PaintsARowNoWiderThanItsOwnSegment()
    {
        // The painter half of the same rule. Every row draws its tokens with a width of "right minus
        // x", so the first token on a row carries that row's whole cut. A row that broke after "ab "
        // must therefore paint narrower than the final row, which runs to the viewport edge — when
        // both were cut at the wrap width they measured the same, and "cd" showed up on both.
        var cd = Editor("ab cd ef");
        cd.DebugForceWrap(5);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, ctx, cd.Width, cd.Height);

        var leadByRow = ctx
            .Texts.Where(t => t.Text.Length > 0 && !char.IsDigit(t.Text[0])) // skip the gutter numbers
            .GroupBy(t => (int)t.Y)
            .OrderBy(g => g.Key)
            .Select(g => g.OrderBy(t => t.X).First())
            .ToList();

        // The RIGHT EDGE, not the width: every token on a row is drawn with a width of "right minus
        // x", and a continuation row starts its off-screen leading tokens at a negative x, which
        // inflates their width without moving the cut. x + w is the cut itself.
        Assert.True(leadByRow.Count >= 2, $"expected at least two painted rows, saw {leadByRow.Count}");
        float firstCut = leadByRow[0].X + leadByRow[0].W;
        float lastCut = leadByRow[^1].X + leadByRow[^1].W;
        Assert.True(
            firstCut < lastCut,
            $"row 0 was cut at {firstCut} and the last row at {lastCut}: a row that broke on a word must be cut shorter"
        );
    }

    [Fact]
    public void Wrap_CutsARowAtItsOwnWordBreak_NotAtTheWrapWidth()
    {
        // "ab cd ef" at 5 columns breaks after "ab " — three columns, not five. The row used to be
        // painted out to the full wrap width, so "cd" appeared at the end of a row that had already
        // handed it to the next one, and the word read as chopped in half.
        var cd = Editor("ab cd ef");
        cd.DebugForceWrap(5);

        var rows = cd.DebugVisualRows();
        Assert.Equal(0, rows[0].Start);
        Assert.Equal(3, rows[0].End);
        Assert.Equal(3, cd.DebugRowCutColumns(0));
    }

    [Fact]
    public void Wrap_CutsTheLastSegmentAtTheViewportEdge()
    {
        // Nothing follows the final segment of a line, so it needs no cut of its own — 0 means
        // "draw to the viewport edge".
        var cd = Editor("ab cd ef");
        cd.DebugForceWrap(5);

        var rows = cd.DebugVisualRows();
        Assert.Equal(0, cd.DebugRowCutColumns(rows.Count - 1));
    }

    [Fact]
    public void Wrap_HardBrokenWordIsCutAtTheWrapWidth()
    {
        // A word longer than the row has to break mid-word — there is no boundary to keep — and then
        // the cut IS the wrap width, because the segment fills it.
        var cd = Editor("abcdefghij");
        cd.DebugForceWrap(4);

        Assert.Equal(4, cd.DebugRowCutColumns(0));
    }

    [Fact]
    public void WordWrap_DefaultsFalse()
    {
        Assert.False(Editor("a").WordWrap);
    }

    [Fact]
    public void Wrap_SplitsLongLineIntoSegments()
    {
        var cd = Editor("abcdefghij");
        cd.DebugForceWrap(5);
        Assert.Equal([(0, 0, 5), (0, 5, 10)], cd.DebugVisualRows().ToArray());
    }

    [Fact]
    public void Wrap_BreaksAtWordBoundaries()
    {
        var cd = Editor("ab cd ef");
        cd.DebugForceWrap(4);
        Assert.Equal([(0, 0, 3), (0, 3, 6), (0, 6, 8)], cd.DebugVisualRows().ToArray());
    }

    [Fact]
    public void Wrap_HardBreaksAnOverlongWord()
    {
        var cd = Editor("abcdef");
        cd.DebugForceWrap(3);
        Assert.Equal([(0, 0, 3), (0, 3, 6)], cd.DebugVisualRows().ToArray());
    }

    [Fact]
    public void Wrap_ShortLineIsOneRow()
    {
        var cd = Editor("hi\nthere");
        cd.DebugForceWrap(10);
        Assert.Equal([(0, 0, 2), (1, 0, 5)], cd.DebugVisualRows().ToArray());
    }

    [Fact]
    public void Wrap_DownArrow_StepsThroughSegments()
    {
        var cd = Editor("abcdefghij\nx");
        cd.DebugForceWrap(5);
        cd.HandleKey(Down, false, false); // from (0,0) → second segment of line 0
        Assert.Equal(0, cd.CaretLine);
        Assert.Equal(5, cd.CaretColumn);
        cd.HandleKey(Down, false, false); // → line 1
        Assert.Equal(1, cd.CaretLine);
        Assert.Equal(0, cd.CaretColumn);
    }

    // ── Gutter: a wrapped line owns ONE line number, on its first row ──

    private static List<RecordingDrawingContext.RecordedText> GutterNumbers(CodeDisplay cd, RecordingDrawingContext ctx)
    {
        // The gutter is the only thing that paints right-aligned digits left of the text origin.
        return ctx.Texts.Where(t => t.HAlign == 2 && t.Text.Length > 0 && t.Text.All(char.IsDigit)).ToList();
    }

    [Fact]
    public void Wrap_DrawsOneLineNumberPerDocumentLine_NotPerVisualRow()
    {
        var cd = Editor("aaa bbb ccc ddd eee\nshort");
        cd.DebugForceWrap(7); // the first line becomes several rows

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, ctx, cd.Width, cd.Height);

        Assert.True(cd.DebugVisualRows().Count(r => r.Line == 0) > 1, "the fixture must actually wrap line 0");

        var numbers = GutterNumbers(cd, ctx).Select(t => t.Text).ToList();
        Assert.Equal(["1", "2"], numbers);
    }

    [Fact]
    public void Wrap_PutsTheNumberOnTheLineFirstRow()
    {
        var cd = Editor("aaa bbb ccc ddd eee\nshort");
        cd.DebugForceWrap(7);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, ctx, cd.Width, cd.Height);

        // "2" sits a full wrapped-line's worth of rows below "1", never one row below it.
        var numbers = GutterNumbers(cd, ctx);
        var first = numbers.Single(t => t.Text == "1");
        var second = numbers.Single(t => t.Text == "2");
        int rowsInLineZero = cd.DebugVisualRows().Count(r => r.Line == 0);
        Assert.Equal(rowsInLineZero, (int)MathF.Round((second.Y - first.Y) / first.H));
    }

    [Fact]
    public void NoWrap_StillDrawsEveryLineNumber()
    {
        var cd = Editor("one\ntwo\nthree");

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, ctx, cd.Width, cd.Height);

        Assert.Equal(["1", "2", "3"], GutterNumbers(cd, ctx).Select(t => t.Text));
    }

    // A foldable header long enough to wrap: its chevron and its click both belong to its first row.
    private static CodeDisplay WrappedFoldableHeader()
    {
        var cd = Editor("if some very long condition here:\n    body one\n    body two\ndone");
        cd.DebugForceWrap(10);
        return cd;
    }

    [Fact]
    public void Wrap_LeavesTheGutterBlankOnContinuationRows()
    {
        var cd = WrappedFoldableHeader();
        Assert.True(cd.IsFoldable(0), "the fixture must have a fold chevron to duplicate");
        var rows = cd.DebugVisualRows();
        Assert.True(rows.Count(r => r.Line == 0) > 1, "the header must actually wrap");

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, ctx, cd.Width, cd.Height);

        int gutter = cd.DebugGutterWidth();
        int h = cd.DebugRowHeight();
        int continuation = Enumerable.Range(1, rows.Count - 1).First(r => rows[r].Line == 0);
        float top = cd.DebugRowY(continuation);

        // No line number beside a continuation row. (Wrapped TEXT records a negative X because the
        // painter shifts the whole line left and clips it, so the gutter is identified by the
        // right-aligned digits it draws, not by x alone.)
        Assert.DoesNotContain(ctx.Texts, t => t.HAlign == 2 && t.Text.All(char.IsDigit) && t.Y >= top && t.Y < top + h);

        // And exactly one fold chevron for the one foldable line, not one per wrapped row. The chevron
        // is the only stroked path drawn INSIDE the gutter column.
        Assert.Equal(1, ctx.Rects.Count(r => r.Op == "StrokePath" && r.X >= 0 && r.X < gutter));

        // The header's own row still carries its number, so the rule blanks continuations, not the gutter.
        float headerTop = cd.DebugRowY(0);
        Assert.Contains(ctx.Texts, t => t.Text == "1" && t.HAlign == 2 && t.Y >= headerTop && t.Y < headerTop + h);
    }

    [Fact]
    public void Wrap_GutterClickOnAContinuationRowDoesNotFold()
    {
        var cd = WrappedFoldableHeader();
        // The gutter hit-test reads laid-out geometry (_contentRect, _gutterW, _textTop), so the
        // control has to have been rendered once or the branch is never reached at all.
        VisualTreeRenderer.Render(cd, new RecordingDrawingContext(), cd.Width, cd.Height);
        var rows = cd.DebugVisualRows();
        int continuation = Enumerable.Range(1, rows.Count - 1).First(r => rows[r].Line == 0);
        int gutterX = cd.DebugGutterWidth() / 2;

        cd.OnMouseDown(MouseButton.Left, gutterX, cd.DebugRowY(continuation) + 2);
        Assert.False(cd.IsFolded(0));

        // The same click on the header's own row does fold it, so the guard is not merely inert.
        cd.OnMouseDown(MouseButton.Left, gutterX, cd.DebugRowY(0) + 2);
        Assert.True(cd.IsFolded(0));
    }

    /// <summary>The ToggleWordWrap chord flips the property from inside the control, so a host that
    /// keeps wrap as a saved preference has no other way to hear about it.</summary>
    [Fact]
    public void WordWrapChanged_FiresOnceOnEachRealChange()
    {
        var cd = new CodeDisplay
        {
            Code = "abc",
            Width = 200,
            Height = 100,
        };
        var seen = new List<bool>();
        cd.WordWrapChanged += on => seen.Add(on);

        cd.WordWrap = true;
        cd.WordWrap = true; // already on - the property's own guard returns before the event
        cd.WordWrap = false;

        Assert.Equal([true, false], seen);
    }
}
