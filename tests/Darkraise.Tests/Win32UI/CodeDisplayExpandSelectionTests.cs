namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Expand / shrink selection (Shift+Alt+Right / Left): grow the selection up the ladder
/// caret → word → line → document, and step back down via a selection-history stack.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayExpandSelectionTests
{
    private const int Left = 0x25,
        Right = 0x27;

    public CodeDisplayExpandSelectionTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    [Fact]
    public void Expand_NoSelection_SelectsWord()
    {
        var cd = Editor("foo bar"); // caret (0,0)
        cd.ExpandSelection();
        Assert.Equal("foo", cd.SelectedText);
    }

    [Fact]
    public void Expand_Word_ToLine()
    {
        var cd = Editor("foo bar");
        cd.ExpandSelection(); // word
        cd.ExpandSelection(); // line
        Assert.Equal("foo bar", cd.SelectedText);
    }

    [Fact]
    public void Expand_Line_ToDocument()
    {
        var cd = Editor("foo bar\nbaz");
        cd.ExpandSelection(); // word
        cd.ExpandSelection(); // line
        cd.ExpandSelection(); // document
        Assert.Equal("foo bar\nbaz", cd.SelectedText);
    }

    [Fact]
    public void Shrink_RestoresPreviousLevels()
    {
        var cd = Editor("foo bar");
        cd.ExpandSelection(); // word
        cd.ExpandSelection(); // line
        Assert.Equal("foo bar", cd.SelectedText);
        cd.ShrinkSelection();
        Assert.Equal("foo", cd.SelectedText);
        cd.ShrinkSelection();
        Assert.False(cd.HasSelection);
    }

    [Fact]
    public void Shrink_EmptyStack_IsNoOp()
    {
        var cd = Editor("foo");
        cd.ShrinkSelection();
        Assert.False(cd.HasSelection);
    }

    [Fact]
    public void ShiftAltRight_Expands()
    {
        var cd = Editor("foo bar");
        cd.HandleKey(Right, ctrl: false, shift: true, alt: true);
        Assert.Equal("foo", cd.SelectedText);
    }

    [Fact]
    public void ShiftAltLeft_Shrinks()
    {
        var cd = Editor("foo bar");
        cd.HandleKey(Right, ctrl: false, shift: true, alt: true); // word
        cd.HandleKey(Right, ctrl: false, shift: true, alt: true); // line
        cd.HandleKey(Left, ctrl: false, shift: true, alt: true); // back to word
        Assert.Equal("foo", cd.SelectedText);
    }

    [Fact]
    public void Expand_WorksWhenReadOnly()
    {
        var cd = new CodeDisplay
        {
            Code = "foo bar",
            Width = 400,
            Height = 200,
        }; // ReadOnly defaults true
        cd.ExpandSelection();
        Assert.Equal("foo", cd.SelectedText);
    }
}
