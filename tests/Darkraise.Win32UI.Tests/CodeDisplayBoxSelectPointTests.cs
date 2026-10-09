namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeLenses;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Box selection (Shift+Alt+drag) maps a mouse point to a (line, visual column). Visual ROWS stop matching
/// document LINES one-for-one as soon as folds hide lines, wrap splits one line across rows, or a code lens
/// reserves an annotation row — so the mapping has to go through the row table, exactly as the regular
/// click-to-caret path does.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayBoxSelectPointTests
{
    public CodeDisplayBoxSelectPointTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    private sealed class LensOnLine(int line) : ICodeLensProvider
    {
        public IEnumerable<CodeLens> GetCodeLenses(CodeLensContext context)
        {
            yield return new CodeLens { Line = line, Text = "2 references" };
        }
    }

    [Fact]
    public void CodeLensRow_DoesNotShiftTheMappedLine()
    {
        var cd = Editor("aaa\nbbb\nccc\nddd");
        cd.AddCodeLensProvider(new LensOnLine(1));
        // Rows: 0 = line 0, 1 = the reserved lens row, 2 = line 1, 3 = line 2, 4 = line 3.
        Assert.Equal(1, cd.DebugBoxPositionAtRow(2, 0).Line);
        Assert.Equal(2, cd.DebugBoxPositionAtRow(3, 0).Line);
    }

    [Fact]
    public void LensRow_ItselfMapsToTheLineItAnnotates()
    {
        var cd = Editor("aaa\nbbb\nccc\nddd");
        cd.AddCodeLensProvider(new LensOnLine(1));
        Assert.Equal(1, cd.DebugBoxPositionAtRow(1, 0).Line); // the lens row belongs to line 1
    }

    [Fact]
    public void FoldedRegion_DoesNotShiftTheMappedLine()
    {
        var cd = Editor("class C\n  a;\n  b;\nafter");
        cd.ToggleFold(0); // lines 1-2 hidden → rows: 0 = line 0, 1 = line 3
        Assert.Equal(3, cd.DebugBoxPositionAtRow(1, 0).Line);
    }

    [Fact]
    public void WrappedRow_MapsToItsOwnLineAndSegmentColumn()
    {
        var cd = Editor("abcdefghij\nxyz");
        cd.DebugForceWrap(5); // rows: 0 = line 0 cols [0,5), 1 = line 0 cols [5,10), 2 = line 1
        var (line, visCol) = cd.DebugBoxPositionAtRow(1, 0);
        Assert.Equal(0, line); // still line 0 — the continuation segment
        Assert.Equal(5, visCol); // the segment starts at visual column 5, not 0
        Assert.Equal(1, cd.DebugBoxPositionAtRow(2, 0).Line);
    }

    [Fact]
    public void UnfoldedUnwrappedRows_StillMapOneForOne()
    {
        var cd = Editor("aaa\nbbb\nccc");
        Assert.Equal(0, cd.DebugBoxPositionAtRow(0, 0).Line);
        Assert.Equal(1, cd.DebugBoxPositionAtRow(1, 0).Line);
        Assert.Equal(2, cd.DebugBoxPositionAtRow(2, 2).Line);
        Assert.Equal(2, cd.DebugBoxPositionAtRow(2, 2).VisCol);
    }
}
