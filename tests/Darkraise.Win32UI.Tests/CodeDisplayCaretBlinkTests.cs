namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Caret-blink state machine on <see cref="CodeDisplay"/>. The blink itself is driven by a focus-gated
/// timer that needs a running message loop, so these tests drive the phase logic directly: the caret shows
/// solid by default, a tick flips it, disabling blink pins it solid, and any caret activity (move or edit)
/// restores it to solid so it never blinks mid-keystroke.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayCaretBlinkTests
{
    private const int Right = 0x27;

    public CodeDisplayCaretBlinkTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    [Fact]
    public void CaretBlink_DefaultsTrue()
    {
        Assert.True(Editor("a").CaretBlink);
    }

    [Fact]
    public void CaretStartsSolid()
    {
        Assert.True(Editor("a").DebugCaretOn);
    }

    [Fact]
    public void Tick_TogglesBlinkPhase()
    {
        var cd = Editor("a");
        cd.DebugBlinkTick();
        Assert.False(cd.DebugCaretOn);
        cd.DebugBlinkTick();
        Assert.True(cd.DebugCaretOn);
    }

    [Fact]
    public void DisablingBlink_PinsCaretSolid()
    {
        var cd = Editor("a");
        cd.DebugBlinkTick(); // phase off
        cd.CaretBlink = false;
        Assert.True(cd.DebugCaretOn);
    }

    [Fact]
    public void CaretMove_RestoresSolidCaret()
    {
        var cd = Editor("abc");
        cd.DebugBlinkTick(); // phase off
        cd.HandleKey(Right, false, false);
        Assert.True(cd.DebugCaretOn);
    }

    [Fact]
    public void Typing_RestoresSolidCaret()
    {
        var cd = Editor("abc");
        cd.DebugBlinkTick(); // phase off
        cd.OnChar('x');
        Assert.True(cd.DebugCaretOn);
    }

    [Fact]
    public void RealTick_DoesNothingWhenNotFocused()
    {
        var cd = Editor("a"); // not focused
        cd.DebugRealBlinkTick();
        Assert.True(cd.DebugCaretOn); // the IsFocused gate short-circuits — no flip
    }

    [Fact]
    public void RealTick_FlipsWhenFocused()
    {
        var cd = Editor("a");
        cd.IsFocused = true;
        cd.DebugRealBlinkTick();
        Assert.False(cd.DebugCaretOn);
    }

    [Fact]
    public void RealTick_DoesNothingWhenBlinkDisabled()
    {
        var cd = Editor("a");
        cd.IsFocused = true;
        cd.CaretBlink = false;
        cd.DebugRealBlinkTick();
        Assert.True(cd.DebugCaretOn); // the CaretBlink gate short-circuits
    }

    [Fact]
    public void Blur_WhileBlinkedOff_RestoresSolidCaret()
    {
        var cd = Editor("a");
        cd.IsFocused = true;
        cd.OnGotFocus();
        cd.DebugRealBlinkTick(); // phase off while focused
        Assert.False(cd.DebugCaretOn);
        cd.IsFocused = false; // the router clears IsFocused before OnLostFocus
        cd.OnLostFocus();
        Assert.True(cd.DebugCaretOn); // not left stuck-hidden across a blur
    }

    [Fact]
    public void GotFocus_ShowsSolidCaret()
    {
        var cd = Editor("a");
        cd.DebugBlinkTick(); // phase off
        cd.IsFocused = true;
        cd.OnGotFocus();
        Assert.True(cd.DebugCaretOn);
    }
}
