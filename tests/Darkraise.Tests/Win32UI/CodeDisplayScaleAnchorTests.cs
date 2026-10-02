namespace Darkraise.Tests.Win32UI;

using System;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A UI-scale change reflows wrapped text, so the editor's pixel scroll offset would land on a
/// different line. It anchors on the top visible document line and its wrap segment instead.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayScaleAnchorTests
{
    private const int Down = 0x28;

    public CodeDisplayScaleAnchorTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class AlwaysHover : IHoverProvider
    {
        public HoverInfo? GetHover(HoverContext context) => new() { Content = "hover" };
    }

    private static CodeDisplay Editor()
    {
        var lines = Enumerable.Range(0, 120).Select(i => $"line {i} " + new string('x', 90));
        return new CodeDisplay
        {
            Code = string.Join(Environment.NewLine, lines),
            Width = 600,
            Height = 300,
            ReadOnly = false,
        };
    }

    private static void Paint(CodeDisplay cd) =>
        VisualTreeRenderer.Render(cd, new RecordingDrawingContext(), cd.Width, cd.Height);

    private static void ScrollDown(CodeDisplay cd, int steps)
    {
        for (int i = 0; i < steps; i++)
            cd.HandleKey(Down, false, false);
    }

    [Fact]
    public void AReflowKeepsTheTopVisibleLine()
    {
        var cd = Editor();
        cd.DebugForceWrap(60);
        Paint(cd);
        ScrollDown(cd, 40);
        Paint(cd);
        var before = cd.TopVisibleAnchorForTest;
        Assert.True(cd.ScrollYForTest > 0, "the editor must actually be scrolled for this to mean anything");

        ContainerControl.RefreshScaleTree(cd);
        cd.DebugForceWrap(30); // the narrower logical viewport a zoom-in produces
        Paint(cd);

        Assert.Equal(before.Line, cd.TopVisibleAnchorForTest.Line);
    }

    [Fact]
    public void WithoutWrapTheTopLineIsKept()
    {
        var cd = Editor();
        Paint(cd);
        ScrollDown(cd, 40);
        Paint(cd);
        var before = cd.TopVisibleAnchorForTest;

        ContainerControl.RefreshScaleTree(cd);
        Paint(cd);

        Assert.Equal(before.Line, cd.TopVisibleAnchorForTest.Line);
    }

    [Fact]
    public void AnEditorThatNeverPaintedDoesNotThrow()
    {
        var cd = new CodeDisplay { Code = "one\ntwo" };

        ContainerControl.RefreshScaleTree(cd); // no metrics yet, so _lineHeight is 0

        Assert.Equal(0, cd.ScrollYForTest);
    }

    [Fact]
    public void TheHoverCardIsDismissed()
    {
        var cd = Editor();
        cd.AddHoverProvider(new AlwaysHover());
        Paint(cd);
        cd.DebugShowHover(2, 2);
        Assert.True(cd.DebugHoverActive, "the hover must be open for this to mean anything");

        ContainerControl.RefreshScaleTree(cd);

        Assert.False(cd.DebugHoverActive);
    }
}
