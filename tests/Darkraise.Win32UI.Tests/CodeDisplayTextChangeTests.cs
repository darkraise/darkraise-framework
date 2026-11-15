using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class CodeDisplayTextChangeTests
{
    private const int Down = 0x28;

    public CodeDisplayTextChangeTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static (CodeDisplay Display, List<TextChange> Changes) Editable(string code)
    {
        var display = new CodeDisplay
        {
            Code = code,
            Width = 400,
            Height = 200,
            ReadOnly = false,
        };
        var changes = new List<TextChange>();
        display.TextChanged += changes.Add;
        return (display, changes);
    }

    [Fact]
    public void Typing_RaisesOneChangeOnTheEditedLine()
    {
        var (display, changes) = Editable("a\nb\nc");
        display.HandleKey(Down, false, false);

        display.OnChar('x');

        Assert.Equal([new TextChange(1, 1, 1, false)], changes);
    }

    [Fact]
    public void UndoAndRedo_RaiseChangesToo()
    {
        var (display, changes) = Editable("a\nb\nc");
        display.OnChar('x');
        changes.Clear();

        display.Undo();
        display.Redo();

        Assert.Equal(2, changes.Count);
        Assert.All(changes, change => Assert.False(change.IsReset));
    }

    [Fact]
    public void SettingCode_RaisesAReset()
    {
        var (display, changes) = Editable("a");

        display.Code = "b\nc";

        Assert.True(Assert.Single(changes).IsReset);
    }

    [Fact]
    public void ReplaceLines_ReplacesWholeLines_AsOneUndoableEdit()
    {
        var (display, changes) = Editable("a\nb\nc");

        display.ReplaceLines(1, 1, ["X", "Y"]);
        var replaced = display.Code;
        display.Undo();

        Assert.Equal("a\nX\nY\nc", replaced);
        Assert.Equal(new TextChange(1, 1, 2, false), changes[0]);
        Assert.Equal("a\nb\nc", display.Code);
    }

    [Theory]
    [InlineData(1, 0, new[] { "n" }, "a\nn\nb\nc")]
    [InlineData(0, 2, new string[0], "c")]
    [InlineData(3, 0, new[] { "d" }, "a\nb\nc\nd")]
    public void ReplaceLines_InsertsAndRemoves(int start, int count, string[] lines, string expected)
    {
        var (display, _) = Editable("a\nb\nc");

        display.ReplaceLines(start, count, lines);

        Assert.Equal(expected, display.Code);
    }

    [Fact]
    public void ReplaceLines_WorksOnAReadOnlyDisplay()
    {
        var display = new CodeDisplay { Code = "a\nb" };

        display.ReplaceLines(0, 1, ["z"]);

        Assert.Equal("z\nb", display.Code);
    }
}
