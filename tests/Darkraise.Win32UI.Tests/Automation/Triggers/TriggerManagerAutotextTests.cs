using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Triggers;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

// Drives the keyboard callback directly on the test thread, with no loop running.
[Collection("TriggerManagerThread")]
public class TriggerManagerAutotextTests
{
    readonly List<int> _erased = [];
    readonly List<string> _replayed = [];
    ModifierKeys _held = ModifierKeys.None;

    TriggerManager NewManager() =>
        new(
            new TriggerOptions(),
            new TriggerEnvironment
            {
                TypedChar = TypedLikeAUsLayout,
                Erase = _erased.Add,
                Modifiers = () => _held,
                Replay = data => _replayed.Add($"{data.Key} {(data.IsKeyUp ? "up" : "down")}"),
            }
        );

    // What a keyboard layout gives for these keys: letters, and characters for Space, Tab and Enter too.
    static char? TypedLikeAUsLayout(KeyboardHookData data) =>
        data.Key switch
        {
            >= KeyCode.A and <= KeyCode.Z => char.ToLowerInvariant((char)data.Key),
            KeyCode.Space => ' ',
            KeyCode.Tab => '\t',
            KeyCode.Enter => '\r',
            _ => null,
        };

    static bool Press(TriggerManager manager, KeyCode key) => manager.OnKeyboardEvent(new KeyboardHookData(key, 0, false, false));

    static void Type(TriggerManager manager, string text)
    {
        foreach (var c in text)
            Assert.False(Press(manager, (KeyCode)char.ToUpperInvariant(c)));
    }

    [Theory]
    [InlineData(KeyCode.Space)]
    [InlineData(KeyCode.Tab)]
    [InlineData(KeyCode.Enter)]
    public void AnAutotext_FiresOnItsEnding_SwallowsIt_AndErasesTheText(KeyCode ending)
    {
        using var manager = NewManager();
        var fired = 0;
        manager.AddAutotext("btw", () => fired++);

        Type(manager, "btw");
        Assert.Equal(0, manager.DrainActionsForTest());

        Assert.True(Press(manager, ending));
        Assert.Equal(1, manager.DrainActionsForTest());
        Assert.Equal(1, fired);
        Assert.Equal(new[] { 3 }, _erased);
    }

    static bool Release(TriggerManager manager, KeyCode key) => manager.OnKeyboardEvent(new KeyboardHookData(key, 0, true, false));

    [Fact]
    public void TheSwallowedEnding_HasItsKeyUpSwallowedToo_ButOnlyOnce()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => { });
        Type(manager, "btw");

        Assert.True(Press(manager, KeyCode.Space));
        Assert.True(Release(manager, KeyCode.Space));
        manager.DrainActionsForTest();

        Assert.Empty(_replayed);
        Assert.False(Press(manager, KeyCode.Space));
        Assert.False(Release(manager, KeyCode.Space));
    }

    [Fact]
    public void AnEndingThatPassesThrough_HasItsKeyUpHeldWithTheExpansion()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => { }, AutotextOptions.DontErase);
        Type(manager, "btw");

        Assert.False(Press(manager, KeyCode.Space));
        Assert.True(Release(manager, KeyCode.Space));
        manager.DrainActionsForTest();

        Assert.Equal(new[] { "Space up" }, _replayed);
    }

    [Fact]
    public void AKeyUpOfAnotherKey_IsHeldAndReplayed_NotSwallowedWithTheEnding()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => { });
        Type(manager, "btw");

        Assert.True(Press(manager, KeyCode.Space));
        Assert.True(Release(manager, KeyCode.B));
        manager.DrainActionsForTest();

        Assert.Equal(new[] { "B up" }, _replayed);
        Assert.False(Release(manager, KeyCode.B));
        Assert.True(Release(manager, KeyCode.Space));
    }

    [Fact]
    public void WithDontErase_TheEndingPassesThrough_AndNothingIsErased()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => { }, AutotextOptions.DontErase);

        Type(manager, "btw");

        Assert.False(Press(manager, KeyCode.Space));
        Assert.Equal(1, manager.DrainActionsForTest());
        Assert.Empty(_erased);
    }

    [Fact]
    public void AnEndingThatCompletesNothing_IsTypedAsUsual()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => { });

        Type(manager, "say");
        Assert.False(Press(manager, KeyCode.Space));
        Assert.Equal(0, manager.DrainActionsForTest());

        Type(manager, "btw");
        Assert.True(Press(manager, KeyCode.Space));
        Assert.Equal(1, manager.DrainActionsForTest());
    }

    [Theory]
    [InlineData(ModifierKeys.Ctrl, KeyCode.Enter)]
    [InlineData(ModifierKeys.Alt, KeyCode.Tab)]
    [InlineData(ModifierKeys.Win, KeyCode.Space)]
    public void AChordIsNotAnEnding(ModifierKeys held, KeyCode key)
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => { });

        Type(manager, "btw");
        _held = held;

        Assert.False(Press(manager, key));
        Assert.Equal(0, manager.DrainActionsForTest());
        Assert.Empty(_erased);
    }

    [Fact]
    public void ShiftDoesNotStopAnEnding()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => { });

        Type(manager, "btw");
        _held = ModifierKeys.Shift;

        Assert.True(Press(manager, KeyCode.Space));
        Assert.Equal(1, manager.DrainActionsForTest());
    }

    [Fact]
    public void ANonePostfixAutotext_FiresOnItsLastCharacter()
    {
        using var manager = NewManager();
        var trigger = manager.AddAutotext("btw", () => { });
        trigger.Postfix = AutotextPostfix.None;

        Type(manager, "bt");
        Assert.Equal(0, manager.DrainActionsForTest());

        Assert.False(Press(manager, KeyCode.W));
        Assert.Equal(1, manager.DrainActionsForTest());
        Assert.Equal(new[] { 3 }, _erased);

        Assert.False(Press(manager, KeyCode.Space));
        Assert.Equal(0, manager.DrainActionsForTest());
    }

    [Fact]
    public void ABlockedHotkeyOnTheEnding_DoesNotCompleteAnAutotext()
    {
        using var manager = NewManager();
        var expanded = 0;
        manager.AddHotkey(KeyCode.Space, ModifierKeys.None, () => { });
        manager.AddAutotext("btw", () => expanded++);
        Type(manager, "btw");

        Assert.True(Press(manager, KeyCode.Space));
        Assert.Equal(1, manager.DrainActionsForTest());
        Assert.Equal(0, expanded);
        Assert.Empty(_erased);
    }

    [Fact]
    public void ABlockedHotkeyKey_IsNotAddedToTheTypedText()
    {
        using var manager = NewManager();
        var expanded = 0;
        manager.AddHotkey(KeyCode.W, ModifierKeys.None, () => { });
        manager.AddAutotext("btw", () => expanded++);
        Type(manager, "bt");

        Assert.True(Press(manager, KeyCode.W));
        Assert.False(Press(manager, KeyCode.Space));
        manager.DrainActionsForTest();
        Assert.Equal(0, expanded);
    }

    [Fact]
    public void AHotkeyThatSharesTheEvent_StillCompletesAnAutotext()
    {
        using var manager = NewManager();
        var expanded = 0;
        manager.AddHotkey(KeyCode.Space, ModifierKeys.None, () => { }).ShareEvent = true;
        manager.AddAutotext("btw", () => expanded++);
        Type(manager, "btw");

        Assert.True(Press(manager, KeyCode.Space));
        Assert.Equal(2, manager.DrainActionsForTest());
        Assert.Equal(1, expanded);
        Assert.Equal(new[] { 3 }, _erased);
    }

    [Fact]
    public void ABlockedHotkey_HasItsKeyUpSwallowedToo_ButOnlyOnce()
    {
        using var manager = NewManager();
        var hotkey = manager.AddHotkey(KeyCode.F13, ModifierKeys.None, () => { });

        Assert.True(Press(manager, KeyCode.F13));
        Assert.True(Release(manager, KeyCode.F13));
        Assert.False(Release(manager, KeyCode.F13));

        Assert.True(Press(manager, KeyCode.F13));
        manager.RemoveHotkey(hotkey);
        Assert.False(Press(manager, KeyCode.F13));
        Assert.False(Release(manager, KeyCode.F13));
    }

    [Fact]
    public void ABlockedHotkeyHeldAcrossASwallowedEnding_HasBothKeyUpsSwallowed()
    {
        using var manager = NewManager();
        manager.AddHotkey(KeyCode.J, ModifierKeys.Ctrl, () => { });
        manager.AddAutotext("btw", () => { });

        _held = ModifierKeys.Ctrl;
        Assert.True(Press(manager, KeyCode.J));
        _held = ModifierKeys.None;
        Type(manager, "btw");
        Assert.True(Press(manager, KeyCode.Space));
        manager.DrainActionsForTest();

        Assert.True(Release(manager, KeyCode.Space));
        Assert.True(Release(manager, KeyCode.J));
        Assert.Empty(_replayed);
    }
}
