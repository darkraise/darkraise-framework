using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Triggers;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

// Drives the keyboard callback directly on the test thread, with no loop running.
[Collection("TriggerManagerThread")]
public class TriggerManagerHoldTests
{
    readonly List<string> _log = [];
    readonly FakeClock _clock = new();

    TriggerManager NewManager() =>
        new(
            new TriggerOptions(),
            new TriggerEnvironment
            {
                TypedChar = UsTyped,
                Erase = count => Log($"erase {count}"),
                Replay = data => Log($"replay {data.ScanCode} {(data.IsKeyUp ? "up" : "down")}"),
                Modifiers = () => ModifierKeys.None,
                Milliseconds = () => _clock.Now,
            }
        );

    static char? UsTyped(KeyboardHookData data) =>
        data.Key switch
        {
            >= KeyCode.A and <= KeyCode.Z => char.ToLowerInvariant((char)data.Key),
            KeyCode.Space => ' ',
            _ => null,
        };

    void Log(string line)
    {
        lock (_log)
            _log.Add(line);
    }

    string[] Snapshot()
    {
        lock (_log)
            return [.. _log];
    }

    static bool Key(TriggerManager manager, KeyCode key, uint sequence = 0, bool up = false, bool injected = false) =>
        manager.OnKeyboardEvent(new KeyboardHookData(key, sequence, up, false, injected));

    static void Type(TriggerManager manager, string text)
    {
        foreach (var c in text)
            Assert.False(Key(manager, (KeyCode)char.ToUpperInvariant(c)));
    }

    [Fact]
    public void AKeyPressedDuringAnExpansion_IsHeld_AndReplayedAfterIt()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => Log("action"));
        Type(manager, "btw");

        Assert.True(Key(manager, KeyCode.Space));
        Assert.True(Key(manager, KeyCode.X, 1));
        Assert.True(Key(manager, KeyCode.X, 2, up: true));
        Assert.Equal(1, manager.DrainActionsForTest());

        Assert.Equal(new[] { "erase 3", "action", "replay 1 down", "replay 2 up" }, Snapshot());
        Assert.False(Key(manager, KeyCode.Y, 3));
    }

    [Fact]
    public void AnInjectedKeyDuringAnExpansion_PassesAndIsNotReplayed()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => Log("action"));
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));

        Assert.False(Key(manager, KeyCode.Back, 5, injected: true));
        manager.DrainActionsForTest();

        Assert.Equal(new[] { "erase 3", "action" }, Snapshot());
    }

    [Fact]
    public void WithDontErase_TheHoldCoversTheReplacementToo()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => Log("action"), AutotextOptions.DontErase);
        Type(manager, "btw");

        Assert.False(Key(manager, KeyCode.Space));
        Assert.True(Key(manager, KeyCode.X, 1));
        manager.DrainActionsForTest();

        Assert.Equal(new[] { "action", "replay 1 down" }, Snapshot());
    }

    [Fact]
    public void AnExpansionThatThrows_StillEndsTheHold()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => throw new InvalidOperationException("boom"));
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        Assert.True(Key(manager, KeyCode.X, 1));

        manager.DrainActionsForTest();

        Assert.Equal(new[] { "erase 3", "replay 1 down" }, Snapshot());
        Assert.False(Key(manager, KeyCode.Y, 2));
    }
}
