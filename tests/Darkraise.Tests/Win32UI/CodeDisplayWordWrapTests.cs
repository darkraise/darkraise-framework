namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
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
