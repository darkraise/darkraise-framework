namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Code folding: indentation-based foldable regions, collapse/expand, the visual-row↔line mapping
/// (hidden lines skipped), caret pulled out of a collapsed region, and fold-aware vertical navigation.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayFoldingTests
{
    private const int Down = 0x28;

    public CodeDisplayFoldingTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    // "if x:" header with a two-line indented body, then a dedented line.
    private const string Sample = "if x:\n    a\n    b\nc";

    [Fact]
    public void IsFoldable_DetectsIndentedBlock()
    {
        var cd = Editor(Sample);
        Assert.True(cd.IsFoldable(0));
        Assert.False(cd.IsFoldable(1));
        Assert.False(cd.IsFoldable(3));
    }

    [Fact]
    public void ToggleFold_HidesRegionLines()
    {
        var cd = Editor(Sample);
        cd.ToggleFold(0);
        Assert.Equal([0, 3], cd.DebugVisibleLines().ToArray()); // lines 1,2 hidden
        Assert.True(cd.IsFolded(0));
    }

    [Fact]
    public void ToggleFold_Twice_Restores()
    {
        var cd = Editor(Sample);
        cd.ToggleFold(0);
        cd.ToggleFold(0);
        Assert.Equal([0, 1, 2, 3], cd.DebugVisibleLines().ToArray());
        Assert.False(cd.IsFolded(0));
    }

    [Fact]
    public void FoldedCaret_MovesToHeader()
    {
        var cd = Editor(Sample);
        cd.HandleKey(Down, false, false); // caret to line 1 (inside the soon-folded region)
        cd.ToggleFold(0);
        Assert.Equal(0, cd.CaretLine); // pulled up to the visible header
    }

    [Fact]
    public void DownArrow_SkipsFoldedRegion()
    {
        var cd = Editor(Sample);
        cd.ToggleFold(0); // caret at line 0, lines 1-2 hidden
        cd.HandleKey(Down, false, false);
        Assert.Equal(3, cd.CaretLine); // jumps over the collapsed body to "c"
    }

    [Fact]
    public void UnfoldAll_ShowsEverything()
    {
        var cd = Editor(Sample);
        cd.ToggleFold(0);
        cd.UnfoldAll();
        Assert.Equal([0, 1, 2, 3], cd.DebugVisibleLines().ToArray());
    }

    [Fact]
    public void FoldAll_CollapsesEveryRegion()
    {
        var cd = Editor("if a:\n    x\nif b:\n    y");
        cd.FoldAll();
        Assert.Equal([0, 2], cd.DebugVisibleLines().ToArray());
    }

    [Fact]
    public void Fold_SurvivesEditAbove_WithShiftedStart()
    {
        var cd = Editor("x\nif y:\n    a\n    b\nz");
        cd.ToggleFold(1); // fold the region whose header is line 1
        Assert.Equal([0, 1, 4], cd.DebugVisibleLines().ToArray());

        cd.HandleKey(0x24, ctrl: true, shift: false); // Ctrl+Home → caret (0,0)
        cd.OnChar('Q'); // edit above the fold, no new line → start index unchanged
        Assert.True(cd.IsFolded(1));
    }
}
