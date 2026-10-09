namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Diff;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Change (diff) gutter: per-line change kind against a baseline, deletion markers, next/previous-change
/// navigation, and the original-text peek. Rendering is verified by inspection.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayDiffGutterTests
{
    public CodeDisplayDiffGutterTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    [Fact]
    public void NoBaseline_NoChanges()
    {
        var cd = Editor("a\nb\nc");
        Assert.False(cd.HasBaseline);
        Assert.Equal(ChangeKind.None, cd.DebugChangeKindAt(1));
    }

    [Fact]
    public void ModifiedLine_IsModified()
    {
        var cd = Editor("a\nB\nc");
        cd.SetBaseline("a\nb\nc");
        Assert.True(cd.HasBaseline);
        Assert.Equal(ChangeKind.None, cd.DebugChangeKindAt(0));
        Assert.Equal(ChangeKind.Modified, cd.DebugChangeKindAt(1));
        Assert.Equal(ChangeKind.None, cd.DebugChangeKindAt(2));
    }

    [Fact]
    public void AddedLine_IsAdded()
    {
        var cd = Editor("a\nb\nc");
        cd.SetBaseline("a\nc");
        Assert.Equal(ChangeKind.Added, cd.DebugChangeKindAt(1));
    }

    [Fact]
    public void DeletedLines_MarkDeletionAbove()
    {
        var cd = Editor("a\nc");
        cd.SetBaseline("a\nb\nc");
        Assert.True(cd.DebugHasDeletionAbove(1)); // "b" removed before current line 1
        var deleted = cd.DiffHunks.Single(h => h.Kind == ChangeKind.Deleted);
        Assert.Equal(1, deleted.BaseStart);
    }

    [Fact]
    public void Edit_RecomputesDiff()
    {
        var cd = Editor("a\nb\nc");
        cd.SetBaseline("a\nb\nc");
        Assert.Empty(cd.DiffHunks); // identical
        cd.HandleKey(0x28, false, false); // Down to line 1
        cd.HandleKey(0x23, false, false); // End of "b"
        cd.OnChar('X'); // "bX" — now modified
        Assert.Equal(ChangeKind.Modified, cd.DebugChangeKindAt(1));
    }

    [Fact]
    public void NextChange_NavigatesAndWraps()
    {
        var cd = Editor("a\nB\nc\nD\ne");
        cd.SetBaseline("a\nb\nc\nd\ne");
        cd.NextChange();
        Assert.Equal(1, cd.CaretLine);
        cd.NextChange();
        Assert.Equal(3, cd.CaretLine);
        cd.NextChange();
        Assert.Equal(1, cd.CaretLine); // wrapped
    }

    [Fact]
    public void Peek_TogglesForModifiedLine()
    {
        var cd = Editor("a\nB\nc");
        cd.SetBaseline("a\nb\nc");
        cd.DebugTogglePeek(1);
        Assert.True(cd.DebugPeekActive);
        cd.DebugTogglePeek(1);
        Assert.False(cd.DebugPeekActive);
    }

    [Fact]
    public void Peek_NotShownForPureAddition()
    {
        var cd = Editor("a\nb\nc");
        cd.SetBaseline("a\nc"); // line 1 is a pure addition — no original to peek
        cd.DebugTogglePeek(1);
        Assert.False(cd.DebugPeekActive);
    }

    [Fact]
    public void ClearBaseline_RemovesChanges()
    {
        var cd = Editor("a\nB\nc");
        cd.SetBaseline("a\nb\nc");
        cd.ClearBaseline();
        Assert.False(cd.HasBaseline);
        Assert.Equal(ChangeKind.None, cd.DebugChangeKindAt(1));
    }

    [Fact]
    public void MixedHunk_ExtraInsertedLinesAreAdded()
    {
        // One baseline line replaced by two current lines: line 1 is modified, line 2 is a pure addition.
        var cd = Editor("a\n1\n2\nc");
        cd.SetBaseline("a\nX\nc");
        Assert.Equal(ChangeKind.Modified, cd.DebugChangeKindAt(1));
        Assert.Equal(ChangeKind.Added, cd.DebugChangeKindAt(2));
    }

    [Fact]
    public void NextChange_ReachesDeletionMarker()
    {
        var cd = Editor("a\nc"); // baseline had "b" between them
        cd.SetBaseline("a\nb\nc");
        cd.NextChange();
        Assert.Equal(1, cd.CaretLine); // the deletion sits before current line 1
    }

    [Fact]
    public void Peek_DismissedOnEdit()
    {
        var cd = Editor("a\nB\nc");
        cd.SetBaseline("a\nb\nc");
        cd.DebugTogglePeek(1);
        Assert.True(cd.DebugPeekActive);
        cd.OnChar('X');
        Assert.False(cd.DebugPeekActive);
    }

    [Fact]
    public void Peek_DismissedOnScroll()
    {
        var cd = Editor(string.Join('\n', System.Linq.Enumerable.Range(0, 100).Select(i => "line " + i)));
        cd.SetBaseline(string.Join('\n', System.Linq.Enumerable.Range(0, 100).Select(i => i == 1 ? "changed" : "line " + i)));
        cd.DebugTogglePeek(1);
        Assert.True(cd.DebugPeekActive);
        ((Darkraise.Win32UI.Controls.IScrollable)cd).HandleScroll(120, false);
        Assert.False(cd.DebugPeekActive);
    }

    [Fact]
    public void IdenticalBaseline_NoPhantomChanges()
    {
        var cd = Editor("a\nb\nc"); // baseline identical to the document (incl. no trailing newline)
        cd.SetBaseline("a\nb\nc");
        Assert.Empty(cd.DiffHunks);
    }
}
