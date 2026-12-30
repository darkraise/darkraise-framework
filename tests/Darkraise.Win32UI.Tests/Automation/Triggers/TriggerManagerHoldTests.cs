using System.Diagnostics;
using System.Globalization;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Triggers;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

// Drives the keyboard callback directly on the test thread, with no loop running.
[Collection("TriggerManagerThread")]
public class TriggerManagerHoldTests
{
    readonly List<string> _log = [];
    readonly FakeClock _clock = new();

    TriggerManager NewManager(Action<KeyboardHookData>? replay = null) =>
        new(
            new TriggerOptions(),
            new TriggerEnvironment
            {
                TypedChar = UsTyped,
                Erase = count => Log($"erase {count}"),
                Replay = replay ?? LogReplay,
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

    void LogReplay(KeyboardHookData data) => Log($"replay {data.ScanCode} {(data.IsKeyUp ? "up" : "down")}");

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

    // Passed at once, the release would come before the press that is still held, and leave Shift down.
    [Fact]
    public void AfterTheLimit_WhatIsHeldGoesOut_AndTheNextKeyBehindIt()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => Log("action"));
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        _clock.Now = 999;
        Assert.True(Key(manager, KeyCode.LShift, 1));

        _clock.Now = 1000;
        Assert.True(Key(manager, KeyCode.LShift, 2, up: true));

        Assert.Equal(2, manager.DrainActionsForTest());
        Assert.Equal(new[] { "erase 3", "action", "replay 1 down", "replay 2 up" }, Snapshot());
        Assert.False(Key(manager, KeyCode.Y, 3));
    }

    [Fact]
    public async Task AfterTheLimit_WhileTheExpansionIsStillRunning_WhatIsHeldGoesOutWithoutWaitingForIt()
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
        Assert.True(Key(manager, KeyCode.Y, 2));
        Assert.Equal(1, manager.DrainActionsForTest());

        Assert.Equal(new[] { "erase 3", "replay 1 down", "replay 2 down" }, Snapshot());
        Assert.False(Key(manager, KeyCode.Y, 3));
        gate.Set();
        await expansion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public void AnExpansionThatOutlastsTheLimit_IsReported_ByNameAndNotFromTheHook()
    {
        using var faults = new RecordedFaults();
        using var manager = NewManager();
        manager.AddAutotext("btw", () => Log("action"));
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));

        _clock.Now = 1000;
        Key(manager, KeyCode.X, 1);
        Assert.Empty(faults.Reports);
        manager.DrainActionsForTest();

        var (source, fault) = Assert.Single(faults.Reports);
        Assert.Equal("Autotext hold", source);
        Assert.Contains("\"btw\"", Assert.IsType<TimeoutException>(fault).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnExpansionThatEndsInTime_IsNotReported()
    {
        using var faults = new RecordedFaults();
        using var manager = NewManager();
        manager.AddAutotext("btw", () => _clock.Now = 999);
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        Assert.True(Key(manager, KeyCode.X, 1));

        manager.DrainActionsForTest();
        _clock.Now = 5000;
        Assert.False(Key(manager, KeyCode.Y, 2));

        Assert.Equal(new[] { "erase 3", "replay 1 down" }, Snapshot());
        Assert.Empty(faults.Reports);
    }

    [Fact]
    public void AnExpansionThatEnds_GivesAnotherNoMoreTime()
    {
        using var faults = new RecordedFaults();
        TriggerManager manager = null!;
        manager = NewManager();
        using var _ = manager;
        manager.AddAutotext("btw", () => _clock.Now = 1400);
        manager.AddAutotext(
            "xyz",
            () =>
            {
                _clock.Now = 1500;
                Key(manager, KeyCode.Q, 1);
            }
        );
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        _clock.Now = 500;
        foreach (var key in new[] { KeyCode.X, KeyCode.Y, KeyCode.Z, KeyCode.Space })
            Key(manager, key, injected: true);

        manager.DrainActionsForTest();

        Assert.Contains("\"xyz\"", Assert.Single(faults.Reports).Fault.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnExpansionThatOutlastedTheLimit_DoesNotEndTheHoldOfALaterOne()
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
        manager.AddAutotext("xyz", () => Log("action2"));
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        var expansion = Task.Run(manager.DrainActionsForTest);
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)), "the expansion never started");
        _clock.Now = 1000;
        Key(manager, KeyCode.Q, 1);
        manager.DrainActionsForTest();

        Type(manager, "xyz");
        Assert.True(Key(manager, KeyCode.Space));
        Assert.True(Key(manager, KeyCode.Q, 2));
        gate.Set();
        await expansion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        manager.DrainActionsForTest();

        Assert.Equal(new[] { "action", "erase 3", "action2", "replay 2 down" }, Snapshot()[^4..]);
    }

    [Fact]
    public void AKeyArrivingDuringTheDrain_PastTheLimit_IsStillHeldBehindTheOnesBeforeIt()
    {
        TriggerManager manager = null!;
        manager = NewManager(data =>
        {
            LogReplay(data);
            _clock.Now += 600;
            if (data.ScanCode == 2)
                Log($"during {Key(manager, KeyCode.Y, 9)}");
        });
        using var _ = manager;
        manager.AddAutotext("btw", () => _clock.Now = 999);
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        Assert.True(Key(manager, KeyCode.X, 1));
        Assert.True(Key(manager, KeyCode.X, 2));

        manager.DrainActionsForTest();

        Assert.Equal(new[] { "erase 3", "replay 1 down", "replay 2 down", "during True", "replay 9 down" }, Snapshot());
    }

    [Fact]
    public async Task AReplayThatDoesNotReturn_HoldsKeysNoLongerThanTheLimit_AndIsReported()
    {
        using var faults = new RecordedFaults();
        using var gate = new ManualResetEventSlim();
        using var stuck = new ManualResetEventSlim();
        using var manager = NewManager(data =>
        {
            if (data.ScanCode == 1)
            {
                stuck.Set();
                gate.Wait(TimeSpan.FromSeconds(10));
            }
            LogReplay(data);
        });
        manager.AddAutotext("btw", () => { });
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        Assert.True(Key(manager, KeyCode.X, 1));
        var drain = Task.Run(manager.DrainActionsForTest);
        Assert.True(stuck.Wait(TimeSpan.FromSeconds(5)), "the held key was never replayed");

        _clock.Now = 999;
        Assert.True(Key(manager, KeyCode.Y, 2));
        _clock.Now = 1000;
        Assert.False(Key(manager, KeyCode.Z, 3));
        manager.DrainActionsForTest();
        Assert.Equal("Autotext hold", Assert.Single(faults.Reports).Source);

        gate.Set();
        await drain.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(new[] { "erase 3", "replay 1 down", "replay 2 down" }, Snapshot());
        Assert.False(Key(manager, KeyCode.Z, 4));
    }

    // Passed ahead of its press, a release leaves the key down for the whole desktop once the press goes out. The replay
    // that does not return is of a key before Shift, or of Shift itself.
    [Theory]
    [InlineData(1u, "replay 1 down")]
    [InlineData(2u, "replay 2 down")]
    public async Task WhileAReplayDoesNotReturn_AReleaseStaysBehindItsHeldPress(uint blocked, string first)
    {
        using var gate = new ManualResetEventSlim();
        using var stuck = new ManualResetEventSlim();
        using var manager = NewManager(data =>
        {
            if (data.ScanCode == blocked)
            {
                stuck.Set();
                gate.Wait(TimeSpan.FromSeconds(10));
            }
            LogReplay(data);
        });
        manager.AddAutotext("btw", () => { });
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        if (blocked == 1)
            Assert.True(Key(manager, KeyCode.X, 1));
        Assert.True(Key(manager, KeyCode.LShift, 2));
        var drain = Task.Run(manager.DrainActionsForTest);
        Assert.True(stuck.Wait(TimeSpan.FromSeconds(5)), "the held key was never replayed");

        _clock.Now = 1000;
        Assert.False(Key(manager, KeyCode.Y, 3));
        Assert.True(Key(manager, KeyCode.LShift, 4, up: true));
        gate.Set();
        await drain.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        manager.DrainActionsForTest();

        var replays = Snapshot()[1..];
        Assert.Equal(first, replays[0]);
        Assert.Equal(new[] { "replay 2 down", "replay 4 up" }, replays[^2..]);
        Assert.False(Key(manager, KeyCode.LShift, 5));
        Assert.False(Key(manager, KeyCode.LShift, 6, up: true));
    }

    // The key pressed again passes the held ones by then, so its release must pass too, unless a press of it waits last.
    [Theory]
    [InlineData("down up", false)]
    [InlineData("up", false)]
    [InlineData("down up down", true)]
    public void AKeyTappedAgainPastTheHeldOnes_ComesUp_UnlessItsLastHeldEventIsAPress(string held, bool waits)
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => Log("action"));
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        foreach (var step in held.Split(' '))
            Assert.True(Key(manager, KeyCode.LShift, 1, up: step == "up"));
        _clock.Now = 1000;
        Assert.True(Key(manager, KeyCode.X, 2));
        _clock.Now = 2000;
        Assert.False(Key(manager, KeyCode.Q, 3));

        Assert.False(Key(manager, KeyCode.LShift, 4));
        Assert.Equal(waits, Key(manager, KeyCode.LShift, 5, up: true));

        manager.DrainActionsForTest();
        var shift = Snapshot().Where(line => line is "replay 1 down" or "replay 1 up" or "replay 5 up");
        Assert.Equal([.. held.Split(' ').Select(step => $"replay 1 {step}"), .. waits ? ["replay 5 up"] : (string[])[]], shift);
    }

    [Fact]
    public void WhenNothingQueuedHasStartedYet_AReleaseStaysBehindItsHeldPress_AndNoReplayIsBlamed()
    {
        using var faults = new RecordedFaults();
        using var manager = NewManager();
        manager.AddAutotext("btw", () => Log("action"));
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        _clock.Now = 1000;
        Assert.True(Key(manager, KeyCode.LShift, 1));

        _clock.Now = 2000;
        Assert.True(Key(manager, KeyCode.LShift, 2, up: true));
        manager.DrainActionsForTest();

        Assert.Equal(new[] { "erase 3", "action", "replay 1 down", "replay 2 up" }, Snapshot());
        Assert.Equal(2, faults.Reports.Length);
        Assert.DoesNotContain("Replaying", faults.Reports[1].Fault.Message, StringComparison.Ordinal);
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

    // A trace listener that writes to a file does this once the disk is full.
    sealed class FailingListener : TraceListener
    {
        public override void Write(string? message) => WriteLine(message);

        public override void WriteLine(string? message)
        {
            if (message?.Contains("boom", StringComparison.Ordinal) == true)
                throw new IOException("There is not enough space on the disk.");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReplayFaultThatCannotBeReported_StillLosesOnlyThatKey(bool handlerFails)
    {
        using var faults = new RecordedFaults();
        AutomationFaults.Handler = handlerFails ? (_, _) => throw new InvalidOperationException("boom") : null;
        using var listener = new FailingListener();
        using var manager = NewManager(data =>
        {
            if (data.ScanCode == 1)
                throw new InvalidOperationException("boom");
            LogReplay(data);
        });
        manager.AddAutotext("btw", () => { });
        Type(manager, "btw");
        Assert.True(Key(manager, KeyCode.Space));
        Assert.True(Key(manager, KeyCode.X, 1));
        Assert.True(Key(manager, KeyCode.X, 2));

        Trace.Listeners.Add(listener);
        try
        {
            manager.DrainActionsForTest();
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        Assert.Equal(new[] { "erase 3", "replay 2 down" }, Snapshot());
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeysArrivingWhileExpansionsFinish_AreSeenOnce_InOrder(bool pastTheLimit)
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
            if (pastTheLimit)
                _clock.Now += 1000;
            gate.Set();
            while (!expansion.IsCompleted)
            {
                var sequence = next++;
                if (!Key(manager, KeyCode.X, sequence))
                    Log($"pass {sequence}");
                Thread.SpinWait(100);
            }
            await expansion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            manager.DrainActionsForTest();
            gate.Dispose();
        }

        AssertSeenOnceInOrder(next - 1);
    }

    void AssertSeenOnceInOrder(uint keys)
    {
        var lines = Snapshot();
        var seen = lines
            .Where(line =>
                line.StartsWith("replay", StringComparison.Ordinal) || line.StartsWith("pass", StringComparison.Ordinal)
            )
            .Select(line => uint.Parse(line.Split(' ')[1], CultureInfo.InvariantCulture));
        Assert.Equal(Enumerable.Range(1, (int)keys).Select(i => (uint)i), seen);
        Assert.Contains(lines, line => line.StartsWith("replay", StringComparison.Ordinal));
    }

    // The limit has passed unnoticed, since no key was pressed. One pressed between the end of the expansion and the first
    // replay must not take it for the replay's.
    [Fact]
    public async Task AKeyPressedJustAsALongExpansionEnds_IsSeenBehindTheHeldOne()
    {
        using var manager = NewManager();
        using var gate = new SemaphoreSlim(0);
        var round = 0;
        var ended = -1;
        manager.AddAutotext(
            "btw",
            () =>
            {
                gate.Wait(TimeSpan.FromSeconds(5));
                Volatile.Write(ref ended, round);
            }
        );
        uint next = 1;
        for (; round < 500; round++)
        {
            Type(manager, "btw");
            Assert.True(Key(manager, KeyCode.Space));
            var expansion = Task.Run(manager.DrainActionsForTest);
            Assert.True(Key(manager, KeyCode.X, next++), "a key during the expansion was not held");
            _clock.Now += 1000;
            gate.Release();
            var waiting = Stopwatch.StartNew();
            while (Volatile.Read(ref ended) != round)
                Assert.True(waiting.Elapsed < TimeSpan.FromSeconds(10), "the expansion never ended");
            for (var i = 0; i < 4; i++)
            {
                var sequence = next++;
                if (!Key(manager, KeyCode.X, sequence))
                    Log($"pass {sequence}");
            }
            await expansion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            manager.DrainActionsForTest();
        }

        AssertSeenOnceInOrder(next - 1);
    }
}
