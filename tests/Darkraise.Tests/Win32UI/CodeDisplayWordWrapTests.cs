namespace Darkraise.Tests.Win32UI;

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
}
