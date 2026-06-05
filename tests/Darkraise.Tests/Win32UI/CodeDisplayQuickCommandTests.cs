namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Small editor commands: zoom (Ctrl++/-/0 → font size) and select-current-line (Ctrl+L).
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayQuickCommandTests
{
    private const int Plus = 0xBB,
        Minus = 0xBD,
        Zero = 0x30,
        L = 0x4C;

    public CodeDisplayQuickCommandTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code = "") =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    [Fact]
    public void ZoomIn_IncreasesFontSize()
    {
        var cd = Editor();
        float before = cd.FontSize;
        cd.ZoomIn();
        Assert.Equal(before + 1f, cd.FontSize);
    }

    [Fact]
    public void ZoomOut_DecreasesFontSize()
    {
        var cd = Editor();
        float before = cd.FontSize;
        cd.ZoomOut();
        Assert.Equal(before - 1f, cd.FontSize);
    }

    [Fact]
    public void ResetZoom_RestoresDefault()
    {
        var cd = Editor();
        cd.ZoomIn();
        cd.ZoomIn();
        cd.ResetZoom();
        Assert.Equal(13f, cd.FontSize);
    }

    [Fact]
    public void Zoom_IsClampedToValidRange()
    {
        var cd = Editor();
        for (int i = 0; i < 200; i++)
            cd.ZoomOut();
        Assert.True(cd.FontSize >= 6f);
        for (int i = 0; i < 200; i++)
            cd.ZoomIn();
        Assert.True(cd.FontSize <= 96f);
    }

    [Fact]
    public void CtrlPlus_ZoomsIn()
    {
        var cd = Editor();
        float before = cd.FontSize;
        cd.HandleKey(Plus, ctrl: true, shift: false);
        Assert.Equal(before + 1f, cd.FontSize);
    }

    [Fact]
    public void CtrlMinus_ZoomsOut()
    {
        var cd = Editor();
        float before = cd.FontSize;
        cd.HandleKey(Minus, ctrl: true, shift: false);
        Assert.Equal(before - 1f, cd.FontSize);
    }

    [Fact]
    public void CtrlZero_Resets()
    {
        var cd = Editor();
        cd.ZoomIn();
        cd.HandleKey(Zero, ctrl: true, shift: false);
        Assert.Equal(13f, cd.FontSize);
    }

    [Fact]
    public void Zoom_WorksWhenReadOnly()
    {
        var cd = new CodeDisplay
        {
            Code = "x",
            Width = 400,
            Height = 200,
        }; // ReadOnly defaults true
        cd.ZoomIn();
        Assert.Equal(14f, cd.FontSize);
    }

    [Fact]
    public void SelectCurrentLine_SelectsTheLine()
    {
        var cd = Editor("abc\ndef");
        cd.SelectCurrentLine();
        Assert.True(cd.HasSelection);
        Assert.Equal("abc", cd.SelectedText);
    }

    [Fact]
    public void CtrlL_SelectsCurrentLine()
    {
        var cd = Editor("abc\ndef");
        cd.HandleKey(L, ctrl: true, shift: false);
        Assert.Equal("abc", cd.SelectedText);
    }

    [Fact]
    public void SelectCurrentLine_CollapsesMultiCaret()
    {
        var cd = Editor("abc\ndef");
        cd.AddCaretBelow();
        cd.SelectCurrentLine();
        Assert.Equal(1, cd.CaretCount);
    }
}
