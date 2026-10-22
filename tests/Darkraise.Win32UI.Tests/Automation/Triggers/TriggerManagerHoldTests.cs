using System.Globalization;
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

    [Fact]
    public void AfterTheLimit_TheHoldEnds_AndWhatWasHeldIsReplayedLate()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => Log("action"));
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        Assert.True(Key(manager, KeyCode.X, 1));

        _clock.Now = 1000;
        Assert.False(Key(manager, KeyCode.Y, 2));

        Assert.Equal(2, manager.DrainActionsForTest());
        Assert.Equal(new[] { "erase 3", "action", "replay 1 down" }, Snapshot());
    }

    [Fact]
    public async Task AfterTheLimit_WhileTheExpansionIsStillRunning_WhatWasHeldIsReplayedWithoutWaitingForIt()
    {
        using var manager = NewManager();
        using var gate = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        manager.AddAutotext(
            "btw",
            () =>
            {
                started.Set();
                gate.Wait(TimeSpan.FromSeconds(10));
                Log("action");
            }
        );
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        var expansion = Task.Run(manager.DrainActionsForTest);
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)), "the expansion never started");
        Assert.True(Key(manager, KeyCode.X, 1));

        _clock.Now = 1000;
        Assert.False(Key(manager, KeyCode.Y, 2));
        Assert.Equal(1, manager.DrainActionsForTest());

        Assert.Equal(new[] { "erase 3", "replay 1 down" }, Snapshot());
        gate.Set();
        await expansion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public void AKeyArrivingDuringTheDrain_PastTheLimit_IsStillHeldBehindTheOnesBeforeIt()
    {
        TriggerManager manager = null!;
        manager = new TriggerManager(
            new TriggerOptions(),
            new TriggerEnvironment
            {
                TypedChar = UsTyped,
                Erase = count => Log($"erase {count}"),
                Replay = data =>
                {
                    Log($"replay {data.ScanCode} down");
                    if (data.ScanCode != 1)
                        return;
                    _clock.Now = 1000;
                    Log($"during {Key(manager, KeyCode.Y, 9)}");
                },
                Modifiers = () => ModifierKeys.None,
                Milliseconds = () => _clock.Now,
            }
        );
        using var _ = manager;
        manager.AddAutotext("btw", () => Log("action"));
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        Assert.True(Key(manager, KeyCode.X, 1));

        manager.DrainActionsForTest();

        Assert.Equal(new[] { "erase 3", "action", "replay 1 down", "during True", "replay 9 down" }, Snapshot());
    }

    [Fact]
    public void AReplayedKeyThatCompletesAnotherTrigger_HoldsTheKeysAfterItUntilThatExpansionEnds()
    {
        TriggerManager manager = null!;
        manager = new TriggerManager(
            new TriggerOptions(),
            new TriggerEnvironment
            {
                TypedChar = UsTyped,
                Erase = count => Log($"erase {count}"),
                Replay = data =>
                {
                    Log($"replay {data.ScanCode} down");
                    manager.OnKeyboardEvent(data with { IsInjected = true });
                },
                Modifiers = () => ModifierKeys.None,
                Milliseconds = () => _clock.Now,
            }
        );
        using var _ = manager;
        manager.AddAutotext("btw", () => Log("action"));
        manager.AddAutotext("xyz", () => Log("action2"));
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        Assert.True(Key(manager, KeyCode.X, 1));
        Assert.True(Key(manager, KeyCode.Y, 2));
        Assert.True(Key(manager, KeyCode.Z, 3));
        Assert.True(Key(manager, KeyCode.Space, 4));
        Assert.True(Key(manager, KeyCode.Q, 5));

        Assert.Equal(2, manager.DrainActionsForTest());

        Assert.Equal(
            new[]
            {
                "erase 3",
                "action",
                "replay 1 down",
                "replay 2 down",
                "replay 3 down",
                "replay 4 down",
                "erase 3",
                "action2",
                "replay 5 down",
            },
            Snapshot()
        );
    }

    [Fact]
    public void AReplayThatThrows_LosesOnlyThatKey_AndStillEndsTheHold()
    {
        using var manager = new TriggerManager(
            new TriggerOptions(),
            new TriggerEnvironment
            {
                TypedChar = UsTyped,
                Erase = count => Log($"erase {count}"),
                Replay = data =>
                {
                    if (data.ScanCode == 1)
                        throw new InvalidOperationException("boom");
                    Log($"replay {data.ScanCode} down");
                },
                Modifiers = () => ModifierKeys.None,
                Milliseconds = () => _clock.Now,
            }
        );
        manager.AddAutotext("btw", () => Log("action"));
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        Assert.True(Key(manager, KeyCode.X, 1));
        Assert.True(Key(manager, KeyCode.X, 2));

        manager.DrainActionsForTest();

        Assert.Equal(new[] { "erase 3", "action", "replay 2 down" }, Snapshot());
        Assert.False(Key(manager, KeyCode.Y, 3));
    }

    [Fact]
    public void BeforeTheLimit_TheHoldStays()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => Log("action"));
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));

        _clock.Now = 999;

        Assert.True(Key(manager, KeyCode.X, 1));
    }

    [Fact]
    public void ReleasingTheHold_ReplaysWhatIsHeld()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => Log("action"));
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        Assert.True(Key(manager, KeyCode.X, 1));

        manager.ReleaseHeld();

        Assert.Equal(new[] { "replay 1 down" }, Snapshot());
        Assert.False(Key(manager, KeyCode.Y, 2));
    }

    [Fact]
    public void WhenTheLoopEnds_WhatIsHeldIsReplayedWithoutWaitingForTheExpansion()
    {
        var hooks = new FakeHooks();
        using var gate = new ManualResetEventSlim();
        using var typed = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        using var finished = new ManualResetEventSlim();
        using var manager = new TriggerManager(
            new TriggerOptions(),
            new TriggerEnvironment
            {
                KeyboardHook = hooks.Keyboard,
                MouseHook = hooks.Mouse,
                WinEventHook = hooks.WinEvent,
                TypedChar = UsTyped,
                Erase = _ => { },
                Replay = data => Log($"replay {data.ScanCode} down"),
                Modifiers = () => ModifierKeys.None,
            }
        );
        manager.RunAsync();
        manager.AddAutotext(
            "btw",
            () =>
            {
                started.Set();
                gate.Wait(TimeSpan.FromSeconds(10));
                finished.Set();
            }
        );
        manager.EnqueueForTest(() =>
        {
            Type(manager, "btw");
            Key(manager, KeyCode.Space);
            Key(manager, KeyCode.X, 1);
            typed.Set();
        });
        Assert.True(typed.Wait(TimeSpan.FromSeconds(5)), "the keys were never sent");
        manager.EnqueueForTest(() => { });
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)), "the expansion never started");

        manager.Stop();

        Assert.Equal(new[] { "replay 1 down" }, Snapshot());
        gate.Set();
        Assert.True(finished.Wait(TimeSpan.FromSeconds(5)), "the expansion never finished");
    }

    [Fact]
    public void TwoExpansionsShareOneHold_UntilTheSecondEnds()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => Log("action"));
        manager.AddAutotext("xyz", () => Log("action2"));
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        Assert.True(Key(manager, KeyCode.Q, 1));
        foreach (var key in new[] { KeyCode.X, KeyCode.Y, KeyCode.Z })
            Key(manager, key, 0, injected: true);
        Assert.True(Key(manager, KeyCode.Space, 0, injected: true));

        Assert.Equal(2, manager.DrainActionsForTest());

        Assert.Equal(new[] { "erase 3", "action", "erase 3", "action2", "replay 1 down" }, Snapshot());
    }

    [Fact]
    public void APauseDuringAHold_StillHoldsTheKeys_UntilTheExpansionEnds()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => Log("action"));
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));

        manager.Disabled = true;
        Assert.True(Key(manager, KeyCode.X, 1));
        manager.DrainActionsForTest();

        Assert.Equal(new[] { "erase 3", "action", "replay 1 down" }, Snapshot());
    }

    [Fact]
    public async Task KeysArrivingWhileExpansionsFinish_AreSeenOnce_InOrder()
    {
        using var manager = NewManager();
        ManualResetEventSlim gate = null!;
        manager.AddAutotext("btw", () => gate.Wait(TimeSpan.FromSeconds(5)));
        uint next = 1;
        for (var round = 0; round < 200; round++)
        {
            gate = new ManualResetEventSlim();
            Type(manager, "btw");
            Assert.True(Key(manager, KeyCode.Space));
            var expansion = Task.Run(manager.DrainActionsForTest);
            Assert.True(Key(manager, KeyCode.X, next++), "a key during the expansion was not held");
            gate.Set();
            while (!expansion.IsCompleted)
            {
                var sequence = next++;
                if (!Key(manager, KeyCode.X, sequence))
                    Log($"pass {sequence}");
                Thread.SpinWait(100);
            }
            await expansion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            gate.Dispose();
        }

        var lines = Snapshot();
        var seen = lines
            .Where(line =>
                line.StartsWith("replay", StringComparison.Ordinal) || line.StartsWith("pass", StringComparison.Ordinal)
            )
            .Select(line => uint.Parse(line.Split(' ')[1], CultureInfo.InvariantCulture));
        Assert.Equal(Enumerable.Range(1, (int)next - 1).Select(i => (uint)i), seen);
        Assert.Contains(lines, line => line.StartsWith("replay", StringComparison.Ordinal));
    }
}
