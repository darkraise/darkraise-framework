namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Caret + navigation tests for <see cref="CodeDisplay"/>. Drives the testable <c>HandleKey</c> hook
/// (which takes explicit ctrl/shift) and inspects the caret via the internal introspection members.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayCaretTests
{
    private const int Left = 0x25,
        Up = 0x26,
        Right = 0x27,
        Down = 0x28,
        PageUp = 0x21,
        PageDown = 0x22,
        End = 0x23,
        Home = 0x24,
        VkA = 0x41;

    // Lines: 0 "line one" (len 8), 1 "  two" (len 5), 2 "third line here" (len 15)
    private const string Doc = "line one\n  two\nthird line here";

    public CodeDisplayCaretTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Make(string code = Doc) =>
        new()
        {
            Code = code,
            Width = 400,
            Height = 200,
        };

    [Fact]
    public void StartsAtOrigin()
    {
        var cd = Make();
        Assert.Equal(0, cd.CaretLine);
        Assert.Equal(0, cd.CaretColumn);
        Assert.False(cd.HasSelection);
    }

    [Fact]
    public void Right_MovesOneColumn()
    {
        var cd = Make();
        cd.HandleKey(Right, ctrl: false, shift: false);
        Assert.Equal((0, 1), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Right_AtLineEnd_WrapsToNextLineStart()
    {
        var cd = Make();
        cd.HandleKey(End, false, false); // (0, 8)
        cd.HandleKey(Right, false, false);
        Assert.Equal((1, 0), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Left_AtLineStart_WrapsToPrevLineEnd()
    {
        var cd = Make();
        cd.HandleKey(Down, false, false); // (1, 0) — caret already at line start
        cd.HandleKey(Left, false, false);
        Assert.Equal((0, 8), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Home_TogglesBetweenFirstNonWhitespaceAndColumnZero()
    {
        var cd = Make();
        cd.HandleKey(Down, false, false); // line 1 "  two"
        cd.HandleKey(End, false, false); // (1, 5)
        cd.HandleKey(Home, false, false); // smart home → first non-whitespace (col 2)
        Assert.Equal((1, 2), (cd.CaretLine, cd.CaretColumn));
        cd.HandleKey(Home, false, false); // already there → column 0
        Assert.Equal((1, 0), (cd.CaretLine, cd.CaretColumn));
        cd.HandleKey(Home, false, false); // back to first non-whitespace
        Assert.Equal((1, 2), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Down_PreservesDesiredColumn_AcrossShortLine()
    {
        var cd = Make();
        for (int i = 0; i < 6; i++)
            cd.HandleKey(Right, false, false); // (0, 6)
        cd.HandleKey(Down, false, false); // line 1 len 5 → clamp to col 5
        Assert.Equal((1, 5), (cd.CaretLine, cd.CaretColumn));
        cd.HandleKey(Down, false, false); // line 2 → desired column 6 restored
        Assert.Equal((2, 6), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void HomeAndEnd_MoveWithinLine()
    {
        var cd = Make();
        cd.HandleKey(Down, false, false);
        cd.HandleKey(Down, false, false); // line 2
        cd.HandleKey(End, false, false);
        Assert.Equal((2, 15), (cd.CaretLine, cd.CaretColumn));
        cd.HandleKey(Home, false, false);
        Assert.Equal((2, 0), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void CtrlHomeAndCtrlEnd_MoveToDocumentBounds()
    {
        var cd = Make();
        cd.HandleKey(End, ctrl: true, shift: false);
        Assert.Equal((2, 15), (cd.CaretLine, cd.CaretColumn));
        cd.HandleKey(Home, ctrl: true, shift: false);
        Assert.Equal((0, 0), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void CtrlRight_JumpsToNextWord()
    {
        var cd = Make();
        cd.HandleKey(Right, ctrl: true, shift: false); // skip "line" + space → start of "one"
        Assert.Equal((0, 5), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void ShiftRight_ExtendsSelection()
    {
        var cd = Make();
        cd.HandleKey(Right, ctrl: false, shift: true);
        Assert.True(cd.HasSelection);
        Assert.Equal("l", cd.SelectedText);
    }

    [Fact]
    public void Right_CollapsesExistingSelectionToRightEdge()
    {
        var cd = Make();
        cd.HandleKey(Right, false, true);
        cd.HandleKey(Right, false, true); // selection (0,0)-(0,2)
        Assert.True(cd.HasSelection);
        cd.HandleKey(Right, false, false); // collapse to right edge, no further move
        Assert.False(cd.HasSelection);
        Assert.Equal((0, 2), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void CtrlA_SelectsWholeDocument()
    {
        var cd = Make();
        cd.HandleKey(VkA, ctrl: true, shift: false);
        Assert.True(cd.HasSelection);
        Assert.Equal((2, 15), (cd.CaretLine, cd.CaretColumn));
        Assert.Equal(Doc, cd.SelectedText);
    }

    [Fact]
    public void PageDownThenPageUp_ReachesLastThenFirstLine()
    {
        var cd = Make();
        cd.HandleKey(PageDown, false, false);
        Assert.Equal(2, cd.CaretLine);
        cd.HandleKey(PageUp, false, false);
        Assert.Equal(0, cd.CaretLine);
    }

    [Fact]
    public void ShiftDown_SelectsAcrossLines()
    {
        var cd = Make();
        cd.HandleKey(Down, ctrl: false, shift: true); // extend from (0,0) down a line
        Assert.True(cd.HasSelection);
        Assert.Equal(1, cd.CaretLine); // caret moved to the next line, anchor stayed on line 0
        Assert.Contains("\n", cd.SelectedText);
    }

    private static CodeDisplay Editable(string code = Doc) =>
        new()
        {
            Code = code,
            Width = 400,
            Height = 200,
            ReadOnly = false,
        };

    [Fact]
    public void Select_SetsTheRangeAcrossLines()
    {
        var cd = Make();
        cd.Select(0, 5, 2, 5);
        Assert.True(cd.HasSelection);
        Assert.Equal((2, 5), (cd.CaretLine, cd.CaretColumn));
        Assert.Equal("one\n  two\nthird", cd.SelectedText);
    }

    [Fact]
    public void Select_BackwardsPutsTheCaretAtTheSecondPosition()
    {
        var cd = Make();
        cd.Select(2, 5, 0, 5);
        Assert.Equal((0, 5), (cd.CaretLine, cd.CaretColumn));
        Assert.Equal("one\n  two\nthird", cd.SelectedText);
    }

    [Fact]
    public void Select_ClampsEveryPositionToTheText()
    {
        var cd = Make();
        cd.Select(-3, -1, 99, 99);
        Assert.Equal((2, 15), (cd.CaretLine, cd.CaretColumn));
        Assert.Equal(Doc, cd.SelectedText);
    }

    [Fact]
    public void Select_WithEqualPositionsPlacesTheCaretAndSelectsNothing()
    {
        var cd = Make();
        cd.SelectAll();
        cd.Select(1, 2, 1, 2);
        Assert.False(cd.HasSelection);
        Assert.Equal((1, 2), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Select_CollapsesSecondaryCarets()
    {
        var cd = Editable();
        cd.AddCaretBelow();
        Assert.Equal(2, cd.CaretCount);
        cd.Select(0, 0, 0, 4);
        Assert.Equal(1, cd.CaretCount);
    }

    [Fact]
    public void Select_RaisesStateChangedOnce()
    {
        var cd = Make();
        int raised = 0;
        cd.StateChanged += () => raised++;
        cd.Select(0, 0, 1, 2);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Select_ScrollsTheCaretIntoView()
    {
        string tall = string.Join("\n", Enumerable.Range(0, 200).Select(i => $"line {i}"));
        var cd = Make(tall);
        VisualTreeRenderer.Render(cd, new RecordingDrawingContext(), cd.Width, cd.Height);
        Assert.Equal(0, cd.VerticalScrollOffset);
        cd.Select(150, 0, 152, 4);
        VisualTreeRenderer.Render(cd, new RecordingDrawingContext(), cd.Width, cd.Height);
        Assert.True(cd.VerticalScrollOffset > 0);
    }

    [Fact]
    public void Select_MakesTypingReplaceTheRange()
    {
        var cd = Editable();
        cd.Select(0, 0, 0, 4);
        cd.OnChar('X');
        Assert.Equal("X one\n  two\nthird line here", cd.Code);
    }
}
