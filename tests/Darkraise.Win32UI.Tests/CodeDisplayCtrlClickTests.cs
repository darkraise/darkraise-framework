namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Navigation;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Ctrl+click runs Go to Definition on the clicked word. The press places the caret and nothing else — no
/// selection drag, no mouse capture — and the jump happens on the release, so a jump that opens another tab
/// never leaves this editor holding either. Alt+click and Shift+Alt+drag keep their meanings. The Alt cases hold
/// a key through <see cref="InputState.KeyDownOverrideForTest"/>, which is process-wide, hence the collection.
/// </summary>
[Collection("LiveInputState")]
public class CodeDisplayCtrlClickTests
{
    private const int VkControl = 0x11;
    private const int VkShift = 0x10;
    private const int VkAlt = 0x12;

    // Two spaces on line 0 so (0, 6) touches no word.
    private const string Sample = "alpha  beta\ngamma delta\nepsilon zeta";

    public CodeDisplayCtrlClickTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class Recorder : IDefinitionProvider
    {
        public List<(int Line, int Column)> Asked { get; } = [];

        public DefinitionResult? GetDefinition(DefinitionContext context)
        {
            Asked.Add((context.Line, context.Column));
            return DefinitionResult.InDocument("components/health.lua", 41, 9);
        }
    }

    private sealed class Probe
    {
        public Probe(bool ctrl)
        {
            Ctrl = ctrl;
            Editor = new CodeDisplay
            {
                Code = Sample,
                Language = CodeLanguage.Lua,
                Width = 600,
                Height = 400,
            };
            Editor.CtrlDownForTest = () => Ctrl;
            Editor.AddDefinitionProvider(Provider);
            Editor.DefinitionRequested += result =>
            {
                Requested.Add(result);
                CaptureAtJump = Editor.HoldsMouseCaptureForTest;
                DragAtJump = Editor.SelectionDragActiveForTest;
            };
        }

        public CodeDisplay Editor { get; }

        public bool Ctrl { get; set; }

        public Recorder Provider { get; } = new();

        public List<DefinitionResult> Requested { get; } = [];

        public bool? CaptureAtJump { get; private set; }

        public bool? DragAtJump { get; private set; }

        public void Press(int line, int column)
        {
            var (x, y) = Editor.PointAtForTest(line, column);
            Editor.RouteMouseDownForTest(x, y);
        }

        public void MoveTo(int line, int column)
        {
            var (x, y) = Editor.PointAtForTest(line, column);
            Editor.RouteMouseMoveForTest(x, y);
        }

        public void Release(int line, int column)
        {
            var (x, y) = Editor.PointAtForTest(line, column);
            Editor.RouteMouseUpForTest(x, y);
        }

        public void Click(int line, int column)
        {
            Press(line, column);
            Release(line, column);
        }
    }

    private static void Holding(System.Func<int, bool> held, System.Action body)
    {
        InputState.KeyDownOverrideForTest = held;
        try
        {
            body();
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }
    }

    [Fact]
    public void A29_CtrlClickOnAWord_GoesToItsDefinitionFromTheClickedPosition()
    {
        var p = new Probe(ctrl: true);

        p.Click(1, 2);

        Assert.Single(p.Requested);
        Assert.Equal([(1, 2)], p.Provider.Asked);
        Assert.Equal((1, 2), (p.Editor.CaretLine, p.Editor.CaretColumn));
        Assert.False(p.Editor.HasSelection);
    }

    [Fact]
    public void A29_ReleasingElsewhereInTheSameWord_StillJumps()
    {
        var p = new Probe(ctrl: true);

        p.Press(1, 1);
        p.Release(1, 4);

        Assert.Single(p.Requested);
        Assert.Equal([(1, 1)], p.Provider.Asked);
    }

    [Fact]
    public void A29_DraggingOffTheWord_NeitherJumpsNorSelects()
    {
        var p = new Probe(ctrl: true);

        p.Press(1, 2);
        p.MoveTo(1, 8);
        p.Release(1, 8);

        Assert.Empty(p.Requested);
        Assert.False(p.Editor.HasSelection);
        Assert.Equal((1, 2), (p.Editor.CaretLine, p.Editor.CaretColumn));
    }

    [Fact]
    public void ACtrlClickOffAnyWord_PlacesTheCaretAndAsksNobody()
    {
        var p = new Probe(ctrl: true);

        p.Click(0, 6);

        Assert.Empty(p.Provider.Asked);
        Assert.Empty(p.Requested);
        Assert.Equal((0, 6), (p.Editor.CaretLine, p.Editor.CaretColumn));
    }

    [Fact]
    public void A29_APlainClick_OnlyMovesTheCaret()
    {
        var p = new Probe(ctrl: false);

        p.Click(1, 2);

        Assert.Empty(p.Provider.Asked);
        Assert.Equal((1, 2), (p.Editor.CaretLine, p.Editor.CaretColumn));
    }

    [Fact]
    public void A43_ACtrlPress_TakesNoCaptureAndStartsNoDrag_AndNeitherIsHeldAtTheJump()
    {
        var p = new Probe(ctrl: true);

        p.Press(1, 2);
        Assert.False(p.Editor.HoldsMouseCaptureForTest);
        Assert.False(p.Editor.SelectionDragActiveForTest);

        p.Release(1, 2);
        Assert.Single(p.Requested);
        Assert.False(p.CaptureAtJump);
        Assert.False(p.DragAtJump);
    }

    [Fact]
    public void A43_APlainClickAfterTheJump_PlacesTheCaretNormally()
    {
        var p = new Probe(ctrl: true);
        p.Click(1, 2);
        Assert.Single(p.Requested);

        p.Ctrl = false;
        p.Press(2, 3);
        Assert.True(p.Editor.HoldsMouseCaptureForTest); // an ordinary press captures, as it always has
        p.Release(2, 3);

        Assert.False(p.Editor.HoldsMouseCaptureForTest);
        Assert.False(p.Editor.SelectionDragActiveForTest);
        Assert.False(p.Editor.HasSelection);
        Assert.Equal((2, 3), (p.Editor.CaretLine, p.Editor.CaretColumn));
        Assert.Single(p.Requested);
    }

    /// <summary>Plain click, Ctrl+click, plain click on one spot inside the double-click window: the last is a
    /// first click, not the second half of a double-click that selects the word.</summary>
    [Fact]
    public void A43_APlainClickOnTheSameSpotRightAfterACtrlClick_IsASingleClick()
    {
        var p = new Probe(ctrl: false);
        p.Click(1, 2);
        p.Ctrl = true;
        p.Click(1, 2);
        p.Ctrl = false;

        p.Click(1, 2);

        Assert.False(p.Editor.HasSelection);
        Assert.Equal((1, 2), (p.Editor.CaretLine, p.Editor.CaretColumn));
    }

    [Fact]
    public void WithNoDefinitionProvider_CtrlClickIsAPlainClick()
    {
        var p = new Probe(ctrl: true);
        p.Editor.ClearDefinitionProviders();

        p.Click(1, 2);

        Assert.Empty(p.Requested);
        Assert.Equal((1, 2), (p.Editor.CaretLine, p.Editor.CaretColumn));
    }

    [Fact]
    public void WithNoSeamSet_CtrlIsReadThroughInputState()
    {
        var p = new Probe(ctrl: false);
        p.Editor.CtrlDownForTest = null;

        Holding(vk => vk == VkControl, () => p.Click(1, 2));

        Assert.Single(p.Requested);
    }

    [Fact]
    public void A29_AltClick_StillAddsACaret_EvenWithCtrlDown()
    {
        var p = new Probe(ctrl: true);

        Holding(vk => vk == VkAlt, () => p.Click(2, 3));

        Assert.Equal(2, p.Editor.CaretCount);
        Assert.Empty(p.Requested);
    }

    [Fact]
    public void ShiftAltDrag_StillSelectsAColumn()
    {
        var p = new Probe(ctrl: false);

        Holding(
            vk => vk is VkAlt or VkShift,
            () =>
            {
                p.Press(0, 1);
                p.MoveTo(2, 3);
                p.Release(2, 3);
            }
        );

        Assert.Equal(3, p.Editor.CaretCount);
        Assert.Empty(p.Requested);
    }
}
