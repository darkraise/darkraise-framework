# Autotext Input Hold Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans (inline). Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Keys the user presses while an autotext expansion types are held and replayed after it, so they never interleave with its Backspaces or replacement.

**Architecture:** The keyboard hook starts a hold when an autotext trigger matches and queues later non-injected keys; the queued expansion action ends the hold in a `finally`, draining the queue in order through a replaceable `Replay` service. A one-second limit and a release at loop end keep a stuck expansion from freezing the keyboard or losing keys.

**Tech Stack:** C# 14 / .NET 10, xUnit v3 on the Microsoft Testing Platform, `Darkraise.Win32UI` automation (`TriggerManager`, `LowLevelHook`, `Keyboard`).

**Spec:** docs/superpowers/specs/2026-10-22-autotext-input-hold-design.md

**Execution:** inline — `claude --model sonnet --effort high` — the owner's standing rule is to execute inline; both tasks score risk 3 (concurrency), so the whole-branch final review by an independent judge is the review seat

**Parallelism:** sequential — both tasks edit `TriggerManager.cs` and the same test file

**Plan review:** 2026-10-22 — dforge:judge-opus — executability 15 / coherence 18 / coverage 18 / assumptions 15 (round 2)

## Global Constraints

- Work in the framework worktree `D:\Repositories\Personal\darkraise-framework-automator` on branch `automator/autotext-input-hold`; never edit or commit in `D:\Repositories\Personal\darkraise-framework`.
- Comments only where the WHY is non-obvious; never describe the task or its callers.
- English only in code, comments, docs and commits. Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period.
- Lines at most 120 characters in new code and tests.
- Run tests with `bash tools/test.sh --project win32ui <text> --timeout 500`; it builds first. Give every command a timeout, and run `dotnet build-server shutdown` at the end of the session.
- Line endings: keep each file's existing endings (`\r\n` files stay `\r\n`); edit with the Edit tool.
- Tests that touch the hook callbacks join the xUnit collection `TriggerManagerThread`.

## Contracts

- `KeyboardHookData(KeyCode Key, uint ScanCode, bool IsKeyUp, bool IsAltDown, bool IsInjected = false)` — `IsInjected` is the new last positional member, true when the hook reports `LLKHF_INJECTED` (0x10).
- `TriggerEnvironment.Replay`: `Action<KeyboardHookData>`, default sends `Keyboard.KeyUp(data.Key)` when `IsKeyUp`, else `Keyboard.KeyDown(data.Key)`.
- `TriggerManager.HoldLimitMilliseconds`: `const long` = 1000 (Task 2).
- `TriggerManager.ReleaseHeld()`: `internal void`, drains the held keys regardless of running expansions (Task 2).
- Task 1 → Task 2, private to `TriggerManager`: `_holdLock` (object), `_held` (`List<KeyboardHookData>`), `_holding` (bool), `_expansions` (int), and the methods `BeginHold()`, `HoldIfExpanding(KeyboardHookData)` (true when the key is held), `EndHold()` and `DrainHeld()`, exactly as Task 1's Step 3 writes them; Task 2 replaces `BeginHold` and `HoldIfExpanding` and adds `ReleaseHeld` after `DrainHeld`.
- A key-up held during a hold is replayed with the rest, so after a `DontErase` match the ending key's own key-up is delayed until the expansion ends; a swallowed (erasing) ending's key-up is still swallowed first, before the hold check.

## Assumptions (evidence)

- Expansion actions run on a thread-pool thread by default: `TriggerManager.ExecuteAction` (`TriggerManager.cs`, `_options.UseThreadPool`, default true in `TriggerOptions.cs`), so the hold ends in the action's own `finally`, not on the loop thread.
- Replayed keys reach the hook again as injected events: `Keyboard.KeyDown`/`KeyUp` go through `Keyboard.SendKey` → `InputSink.Current.SendInput` (`Keyboard.cs:259-283`), and the documentation of `KBDLLHOOKSTRUCT` (https://learn.microsoft.com/windows/win32/api/winuser/ns-winuser-kbdllhookstruct) says `LLKHF_INJECTED` (0x10) is set for events injected from any process; `LowLevelHook.SetKeyboardHook` filters nothing today (read 2026-10-22).
- Three existing tests in `TriggerManagerAutotextTests.cs` send a key after a match without draining the queue (`TheSwallowedEnding_HasItsKeyUpSwallowedToo_ButOnlyOnce`, `AnEndingThatPassesThrough_KeepsItsKeyUp`, `AKeyUpOfAnotherKey_IsNotSwallowed`): with the hold they must drain first or expect the held key, so Task 1 edits them (plan review round 1).
- That file's default `Replay` would send real key events on the test machine, so Task 1 replaces it there with a recording one.
- The test project builds with `TreatWarningsAsErrors` (`Darkraise.Win32UI.Tests.csproj:10`) and the xunit analyzers: tests `await` tasks (`WaitAsync` with `TestContext.Current.CancellationToken`) and never call `Task.Wait`.
- `OnKeyboardEvent` runs on the hook thread and is called directly by the unit tests; `DrainActionsForTest` runs the queued actions on the calling thread (`TriggerManager.cs`, read 2026-10-22).
- Tasks 1 and 2 are heavy by the plan rubric (risk 3) and execute inline on the owner's standing instruction; `plan-lint` warns about it and the warning is accepted.
- A desktop test cannot prove the real-keyboard path (a test's own injected keys are not held): the owner checks it by hand after merge, as the spec says.

## Task index

1. Hold and replay while an expansion runs
2. Limit, release at loop end, stress test, changelog

---

### Task 1: Hold and replay while an expansion runs

**Files:**
- Modify: `src/Darkraise.Win32UI/Automation/Triggers/LowLevelHook.cs:33-38,140`
- Modify: `src/Darkraise.Win32UI/Automation/Triggers/TriggerEnvironment.cs` (after `Erase`)
- Modify: `src/Darkraise.Win32UI/Automation/Triggers/TriggerManager.cs` (fields, `OnKeyboardEvent`, `MatchAutotext`, new methods)
- Create: `tests/Darkraise.Win32UI.Tests/Automation/Triggers/TriggerManagerHoldTests.cs`
- Modify: `tests/Darkraise.Win32UI.Tests/Automation/Triggers/TriggerManagerAutotextTests.cs` (`NewManager`, three tests)

**Interfaces:**
- Consumes: nothing from an earlier task.
- Produces: `KeyboardHookData.IsInjected` and `TriggerEnvironment.Replay` (see Contracts), and the hold fields `_holdLock`, `_held`, `_holding`, `_expansions` that Task 2 extends.

**Implementer:** dforge:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 3 = 4

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/Automation/Triggers/TriggerManagerHoldTests.cs`:

```csharp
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
```

`DrainActionsForTest` runs each action through `SafeExecute`, which reports a throw through `AutomationFaults` instead of rethrowing, so the test asserts on the log and the hold, not on an exception.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test.sh --project win32ui TriggerManagerHoldTests --timeout 500`
Expected: build error (`KeyboardHookData` has no fifth argument, `TriggerEnvironment` has no `Replay`).

- [ ] **Step 3: Write the implementation**

In `LowLevelHook.cs`, replace the record (line 140):

```csharp
public readonly record struct KeyboardHookData(KeyCode Key, uint ScanCode, bool IsKeyUp, bool IsAltDown);
```

with:

```csharp
public readonly record struct KeyboardHookData(
    KeyCode Key,
    uint ScanCode,
    bool IsKeyUp,
    bool IsAltDown,
    bool IsInjected = false
);
```

and in `SetKeyboardHook` replace

```csharp
                        (data.Flags & 0x20) != 0
                    ); // LLKHF_ALTDOWN
```

with

```csharp
                        (data.Flags & 0x20) != 0, // LLKHF_ALTDOWN
                        (data.Flags & 0x10) != 0 // LLKHF_INJECTED
                    );
```

In `TriggerEnvironment.cs`, after the `Erase` property (which ends with `};` before the comment `// ToUnicodeEx resolves`), add:

```csharp
    public Action<KeyboardHookData> Replay { get; init; } =
        data =>
        {
            if (data.IsKeyUp)
                Keyboard.KeyUp(data.Key);
            else
                Keyboard.KeyDown(data.Key);
        };

```

In `TriggerManager.cs`:

1. After the field `KeyCode? _swallowedEnding; // hook thread only` add:

```csharp
    readonly object _holdLock = new();
    readonly List<KeyboardHookData> _held = [];
    bool _holding;
    int _expansions;
```

2. In `OnKeyboardEvent`, after

```csharp
        if (swallowed && data.IsKeyUp)
            return true;
```

add:

```csharp
        if (!data.IsInjected && HoldIfExpanding(data))
            return true;
```

3. In `MatchAutotext`, replace

```csharp
            _actionQueue.Enqueue(() =>
            {
                if (erase > 0)
                    _environment.Erase(erase);

                if (action is not null)
                    action();
                else
                    Keyboard.SendText(replacement);
            });
            return trigger;
```

with

```csharp
            BeginHold();
            _actionQueue.Enqueue(() =>
            {
                try
                {
                    if (erase > 0)
                        _environment.Erase(erase);

                    if (action is not null)
                        action();
                    else
                        Keyboard.SendText(replacement);
                }
                finally
                {
                    EndHold();
                }
            });
            return trigger;
```

4. Immediately after `MatchAutotext` (before `void TrackVisit` or the next member; keep it next to the autotext code) add:

```csharp
    void BeginHold()
    {
        lock (_holdLock)
        {
            _holding = true;
            _expansions++;
        }
    }

    bool HoldIfExpanding(KeyboardHookData data)
    {
        lock (_holdLock)
        {
            if (!_holding)
                return false;
            _held.Add(data);
            return true;
        }
    }

    void EndHold()
    {
        lock (_holdLock)
        {
            if (_expansions > 0)
                _expansions--;
        }
        DrainHeld();
    }

    // The hold ends only on an empty check made under the lock the hook appends under, so no key can arrive between
    // the last replay and the end of the hold; a key that arrives during a replay is replayed after it.
    void DrainHeld()
    {
        while (true)
        {
            KeyboardHookData[] batch;
            lock (_holdLock)
            {
                if (_expansions > 0)
                    return;
                if (_held.Count == 0)
                {
                    _holding = false;
                    return;
                }
                batch = [.. _held];
                _held.Clear();
            }
            foreach (var data in batch)
                _environment.Replay(data);
        }
    }
```

- [ ] **Step 4: Adapt the existing autotext tests**

In `TriggerManagerAutotextTests.cs`, add a recording list and replace the unsafe default `Replay`:

```csharp
    readonly List<string> _replayed = [];
```

and in `NewManager`'s `TriggerEnvironment` initialiser, after `Modifiers = () => _held,` add:

```csharp
                Replay = data => _replayed.Add($"{data.Key} {(data.IsKeyUp ? "up" : "down")}"),
```

Replace the three tests with:

```csharp
    [Fact]
    public void TheSwallowedEnding_HasItsKeyUpSwallowedToo_ButOnlyOnce()
    {
        using var manager = NewManager();
        manager.AddAutotext("btw", () => { });
        Type(manager, "btw");

        Assert.True(Press(manager, KeyCode.Space));
        Assert.True(Release(manager, KeyCode.Space));
        manager.DrainActionsForTest();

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
    public void AKeyUpOfAnotherKey_IsNotSwallowed()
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
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `bash tools/test.sh --project win32ui TriggerManager --timeout 500`
Expected: PASS, no failures (the new tests plus every existing `TriggerManager*` test).

- [ ] **Step 6: Commit**

```bash
git add src tests
git commit -m "fix(triggers): hold keys while an autotext expands"
```

---

### Task 2: Limit, release at loop end, stress test, changelog

**Files:**
- Modify: `src/Darkraise.Win32UI/Automation/Triggers/TriggerManager.cs` (`BeginHold`, `HoldIfExpanding`, new `ReleaseHeld`, loop `finally`)
- Modify: `tests/Darkraise.Win32UI.Tests/Automation/Triggers/TriggerManagerHoldTests.cs`
- Modify: `CHANGELOG.md` (Unreleased, `### Added` and `### Fixed`)

**Interfaces:**
- Consumes: the hold fields and `DrainHeld` from Task 1 (see Contracts).
- Produces: `HoldLimitMilliseconds` and `ReleaseHeld()` (see Contracts).

**Implementer:** dforge:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 3 = 5

- [ ] **Step 1: Write the failing tests**

Add inside `TriggerManagerHoldTests`, after the last test:

```csharp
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
            }
            await expansion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            gate.Dispose();
        }

        var lines = Snapshot();
        var seen = lines
            .Where(line => line.StartsWith("replay") || line.StartsWith("pass"))
            .Select(line => uint.Parse(line.Split(' ')[1]));
        Assert.Equal(Enumerable.Range(1, (int)next - 1).Select(i => (uint)i), seen);
        Assert.Contains(lines, line => line.StartsWith("replay"));
    }
```

The loop test's `Replay` logs even a key-up as `down`; it presses only key-downs. The stress test's expansion waits on a gate that the test thread opens only after its first key was held, so every round holds at least one key and a stub with no hold fails the `Assert.True`. The `gate` captured by the action is the one assigned last, which is why it is reassigned before each round's `Space` press.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test.sh --project win32ui TriggerManagerHoldTests --timeout 500`
Expected: build error (`ReleaseHeld` does not exist).

- [ ] **Step 3: Write the implementation**

In `TriggerManager.cs`:

1. Add the constant and the deadline next to the Task 1 fields:

```csharp
    const long HoldLimitMilliseconds = 1000;
    long _holdDeadline;
```

2. Replace `BeginHold` with:

```csharp
    void BeginHold()
    {
        lock (_holdLock)
        {
            _holding = true;
            _expansions++;
            _holdDeadline = _environment.Milliseconds() + HoldLimitMilliseconds;
        }
    }
```

3. Replace `HoldIfExpanding` with:

```csharp
    bool HoldIfExpanding(KeyboardHookData data)
    {
        lock (_holdLock)
        {
            if (!_holding)
                return false;
            if (_environment.Milliseconds() >= _holdDeadline)
            {
                // The expansion has overrun: stop holding rather than freeze the keyboard behind it.
                _holding = false;
                _expansions = 0;
                _actionQueue.Enqueue(DrainHeld);
                return false;
            }
            _held.Add(data);
            return true;
        }
    }
```

4. Add after `DrainHeld`:

```csharp
    internal void ReleaseHeld()
    {
        lock (_holdLock)
            _expansions = 0;
        DrainHeld();
    }
```

5. In `MessageLoop`'s `finally`, after `UninstallHooks();` add `ReleaseHeld();` so the block reads:

```csharp
            ApplyChanges();
            UninstallHooks();
            ReleaseHeld();
            DestroyDisplayWindow();
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `bash tools/test.sh --project win32ui TriggerManager --timeout 500`
Expected: PASS.

- [ ] **Step 5: Changelog and commit**

In `CHANGELOG.md`, Unreleased `### Added`, add:

```markdown
- `KeyboardHookData.IsInjected`: whether the keyboard hook reported the event as injected (`LLKHF_INJECTED`), such as the keys an expansion sends itself.
```

and at the top of `### Fixed`:

```markdown
- `TriggerManager` autotext: keys the user presses while an expansion erases and types are held and replayed after it, so they no longer land between its Backspaces and the replacement. The hold ends when the expansion does, after at most one second, or when the trigger manager stops.
```

```bash
git add src tests CHANGELOG.md
git commit -m "fix(triggers): bound the hold, release it at loop end"
```

- [ ] **Step 6: Mutation-check two guards**

The tree is clean after Step 5, so `git checkout -- <file>` restores safely. Remove the `ReleaseHeld();` line from the loop `finally` in `TriggerManager.cs` and run `bash tools/test.sh --project win32ui TriggerManagerHoldTests --timeout 500`: `WhenTheLoopEnds_WhatIsHeldIsReplayedWithoutWaitingForTheExpansion` must fail. Run `git checkout -- src/Darkraise.Win32UI/Automation/Triggers/TriggerManager.cs`. Remove `_actionQueue.Enqueue(DrainHeld);` and run the class again: `AfterTheLimit_TheHoldEnds_AndWhatWasHeldIsReplayedLate` must fail on its count of 2. Restore the file the same way, rerun the class, and expect PASS and a clean `git status`. Finally run the whole Win32UI suite once: `bash tools/test.sh --project win32ui --timeout 1400` (background, expected to take about 10 minutes) and expect `passed`.
