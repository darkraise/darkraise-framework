// tests/Darkraise.Imaging.Editor.Tests/Input/ShortcutManagerTests.cs
using System.Collections.Immutable;
using System.IO;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Input;

public sealed class ShortcutManagerTests
{
    [Fact]
    public void Defaults_StaticInitializerSucceeds_AndEveryChordIsUnique()
    {
        // Regression guard for the 2026-07-04 table: "Ctrl+Plus"/"Ctrl+Minus" threw FormatException
        // inside the static initializer, so merely touching Defaults raised TypeInitializationException.
        var defaults = ShortcutTable.Defaults;

        Assert.NotEmpty(defaults);
        Assert.Equal(defaults.Length, defaults.Select(b => b.Chord).Distinct().Count());
        Assert.Equal(defaults.Length, defaults.Select(b => b.Command).Distinct().Count());
    }

    [Fact]
    public void Defaults_SpellTheOemChords_TheWayKeyChordParses()
    {
        var byCommand = ShortcutTable.Defaults.ToDictionary(b => b.Command);

        Assert.Equal(new KeyChord(0xBB, true, false, false), byCommand[CommandId.ZoomIn].Chord); // VK_OEM_PLUS
        Assert.Equal(new KeyChord(0xBD, true, false, false), byCommand[CommandId.ZoomOut].Chord); // VK_OEM_MINUS
        Assert.Equal(new KeyChord(0xDE, true, false, false), byCommand[CommandId.ToggleGrid].Chord); // VK_OEM_7, needs H2-03
        Assert.Equal(new KeyChord(0xBA, true, false, false), byCommand[CommandId.ToggleGuides].Chord); // VK_OEM_1
        Assert.Equal(new KeyChord(0x20, false, false, false), byCommand[CommandId.TemporaryPan].Chord); // VK_SPACE
    }

    [Fact]
    public void TheClipboardFamily_IsBound_WithTheStandardChords()
    {
        var byCommand = ShortcutTable.Defaults.ToDictionary(b => b.Command);

        // FR-INT-01/02 are Critical, ClipboardService implements all four and MenuBarBuilder already
        // ships all four Edit rows, but nothing bound a chord to any of them. The doc/table parity
        // test could not see the gap, because the doc had no row for them either.
        Assert.Equal(KeyChord.Parse("Ctrl+X"), byCommand[CommandId.Cut].Chord);
        Assert.Equal(KeyChord.Parse("Ctrl+C"), byCommand[CommandId.Copy].Chord);
        Assert.Equal(KeyChord.Parse("Ctrl+Shift+C"), byCommand[CommandId.CopyMerged].Chord);
        Assert.Equal(KeyChord.Parse("Ctrl+V"), byCommand[CommandId.Paste].Chord);
        Assert.All(
            new[] { CommandId.Cut, CommandId.Copy, CommandId.CopyMerged, CommandId.Paste },
            id => Assert.Equal(ShortcutScope.Global, byCommand[id].Scope)
        );
    }

    [Fact]
    public void EveryToolCommand_HasExactlyOneBareLetterChord()
    {
        foreach (var id in Enum.GetValues<CommandId>())
        {
            if (!id.ToString().StartsWith("Tool", StringComparison.Ordinal))
                continue;
            var row = Assert.Single(ShortcutTable.Defaults.Where(b => b.Command == id));
            Assert.True(!row.Chord.Ctrl && !row.Chord.Shift && !row.Chord.Alt, $"{id} is not bare");
            Assert.InRange(row.Chord.KeyCode, (int)'A', (int)'Z');
        }
    }

    [Fact]
    public void ModifierlessKey_IsSuppressedOnlyWhileTextInputHasFocus()
    {
        // Discriminates suppression from absence: the same chord must fire when focus is elsewhere.
        Assert.False(Run(CommandId.ToolBrush, "B", textFocused: true));
        Assert.True(Run(CommandId.ToolBrush, "B", textFocused: false));

        static bool Run(CommandId id, string chord, bool textFocused)
        {
            var d = new CommandDispatcher();
            var fired = false;
            d.Register(
                id,
                () =>
                {
                    fired = true;
                    return Task.CompletedTask;
                }
            );
            var mgr = new ShortcutManager(d, () => textFocused);
            var handled = mgr.Process(KeyChord.Parse(chord));
            Assert.Equal(handled, fired); // handled and fired must agree, never one without the other
            return handled;
        }
    }

    [Fact]
    public void SpaceIsSuppressedWhileTyping_ButCtrlZStaysLive()
    {
        var d = new CommandDispatcher();
        d.Register(CommandId.TemporaryPan, () => Task.CompletedTask);
        d.Register(CommandId.Undo, () => Task.CompletedTask);
        var mgr = new ShortcutManager(d, () => true);

        Assert.False(mgr.Process(KeyChord.Parse("Space"))); // typing a space must reach the field
        Assert.True(mgr.Process(KeyChord.Parse("Ctrl+Z"))); // edit family stays global
    }

    [Fact]
    public void UnknownChord_AndUnregisteredCommand_AreBothUnhandled()
    {
        var mgr = new ShortcutManager(new CommandDispatcher(), () => false);

        Assert.False(mgr.Process(KeyChord.Parse("F13"))); // not in the table at all
        Assert.False(mgr.Process(KeyChord.Parse("B"))); // in the table, no handler registered
        Assert.Null(mgr.LastInvocation);
    }

    [Fact]
    public async Task Process_ExposesTheInFlightInvocation_ForAsyncHandlers()
    {
        var d = new CommandDispatcher();
        var completed = false;
        d.Register(
            CommandId.Undo,
            async () =>
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
                completed = true;
            }
        );
        var mgr = new ShortcutManager(d, () => false);

        Assert.True(mgr.Process(KeyChord.Parse("Ctrl+Z")));
        Assert.False(completed); // proves the handler really is asynchronous
        await mgr.LastInvocation!;
        Assert.True(completed);
    }

    [Fact]
    public void DispatchCount_SeparatesADispatchFromADrop_WhereLastInvocationCannot()
    {
        // The GuiVerify bucket-and-gradient gate asked "did this chord dispatch?" by snapshotting
        // LastInvocation and waiting for a DIFFERENT task to appear. That signal is unsound, and this
        // test pins why: a handler that returns Task.CompletedTask makes the async InvokeAsync complete
        // synchronously, and the runtime hands back its CACHED completed-task singleton every time — so
        // back-to-back synchronous commands leave the very same object in the field, and the gate read a
        // real dispatch as a dropped chord. DispatchCount is the signal that survives that.
        var d = new CommandDispatcher();
        d.Register(CommandId.SwapColors, () => Task.CompletedTask);
        d.Register(CommandId.ResetColors, () => Task.CompletedTask);
        var mgr = new ShortcutManager(d, () => false);

        Assert.Equal(0, mgr.DispatchCount);
        Assert.True(mgr.Process(KeyChord.Parse("X")));
        var afterFirst = mgr.LastInvocation;
        Assert.Equal(1, mgr.DispatchCount);

        Assert.True(mgr.Process(KeyChord.Parse("D")));
        // The trap, asserted rather than merely described. Assert.True rather than Assert.Same purely so
        // this can carry a message: it pins a BCL implementation detail, and a bare reference mismatch
        // here would read as application breakage when it is the opposite.
        Assert.True(
            ReferenceEquals(afterFirst, mgr.LastInvocation),
            "two synchronously-completing dispatches no longer share one cached Task object. Nothing "
                + "here is broken: the runtime changed its completed-task caching, which only makes "
                + "LastInvocation less misleading. Relax or delete this assertion — but do NOT go back "
                + "to comparing LastInvocation by reference, because InvokeAsync's early return for an "
                + "unregistered or CanRun-refused command can still repeat a task object."
        );
        Assert.Equal(2, mgr.DispatchCount); // and the signal that still tells the two apart
    }

    [Fact]
    public void DispatchCount_DoesNotMove_WhenAChordIsActuallyDropped()
    {
        // The other half: a counter that ticked on every keystroke would call a drop a dispatch, which is
        // the failure the bucket-and-gradient wait exists to catch. Each of the five reachable drop
        // paths — text-focus suppression, no binding, out-of-scope, CanExecute, and a held capture —
        // must leave it alone. The scope drop is exercised in ShortcutScopeInventoryTests, whose Fires
        // helper asserts this same counter on every binding in both modes; the four below are the ones
        // reachable on a manager built without an activeScope, which is what this one is.
        var d = new CommandDispatcher();
        d.Register(CommandId.ResetColors, () => Task.CompletedTask);
        d.Register(CommandId.Undo, () => Task.CompletedTask, canExecute: () => false);

        var suppressed = new ShortcutManager(d, () => true);
        Assert.False(suppressed.Process(KeyChord.Parse("D"))); // text field has focus
        Assert.Equal(0, suppressed.DispatchCount);

        var live = new ShortcutManager(d, () => false);
        Assert.False(live.Process(KeyChord.Parse("F13"))); // no binding
        Assert.False(live.Process(KeyChord.Parse("Ctrl+Z"))); // CanExecute says no
        Assert.Equal(0, live.DispatchCount);

        using (live.SuspendForCapture())
        {
            Assert.False(live.Process(KeyChord.Parse("D"))); // a capture holds dispatch
            Assert.Equal(0, live.DispatchCount);
        }

        Assert.True(live.Process(KeyChord.Parse("D"))); // and it moves once the chord really runs
        Assert.Equal(1, live.DispatchCount);
    }

    [Fact]
    public void NullOverride_Unbinds_AndMalformedOverride_KeepsTheDefault()
    {
        var overrides = ImmutableDictionary<string, string?>
            .Empty.Add("ToolLasso", null) // explicit unbind
            .Add("ToolWand", "Ctrl+Plus"); // not KeyChord grammar; must not throw
        var mgr = new ShortcutManager(new CommandDispatcher(), () => false, overrides);

        Assert.DoesNotContain(mgr.Effective, e => e.Binding.Command == CommandId.ToolLasso);
        var wand = mgr.Effective.Single(e => e.Binding.Command == CommandId.ToolWand);
        Assert.Equal(KeyChord.Parse("W"), wand.Binding.Chord);
        Assert.False(wand.IsUserOverride); // a rejected override is not an override
    }

    [Fact]
    public void OverrideCollidingWithADefault_FiresTheOverride_AndUnbindsTheDisplacedDefault()
    {
        // ToolMove's override claims "B", which is ToolBrush's default bare-letter chord. A single-pass
        // table-order resolution would let ToolBrush's later default overwrite ToolMove's claim.
        var overrides = ImmutableDictionary<string, string?>.Empty.Add("ToolMove", "B");
        var d = new CommandDispatcher();
        var moveFired = false;
        var brushFired = false;
        d.Register(
            CommandId.ToolMove,
            () =>
            {
                moveFired = true;
                return Task.CompletedTask;
            }
        );
        d.Register(
            CommandId.ToolBrush,
            () =>
            {
                brushFired = true;
                return Task.CompletedTask;
            }
        );
        var mgr = new ShortcutManager(d, () => false, overrides);

        Assert.True(mgr.Process(KeyChord.Parse("B")));
        Assert.True(moveFired); // the override must fire
        Assert.False(brushFired); // the displaced default must never fire

        var move = mgr.Effective.Single(e => e.Binding.Command == CommandId.ToolMove);
        Assert.True(move.IsUserOverride);
        Assert.Equal(KeyChord.Parse("B"), move.Binding.Chord);

        // The displaced default must not appear at all: Effective must never advertise a chord
        // that will not actually fire for the command it names.
        Assert.DoesNotContain(mgr.Effective, e => e.Binding.Command == CommandId.ToolBrush);
        Assert.DoesNotContain(
            mgr.Effective,
            e => e.Binding.Chord == KeyChord.Parse("B") && e.Binding.Command != CommandId.ToolMove
        );
    }

    [Fact]
    public void ADisabledShortcutSaysWhyButStillLetsTheKeyThrough()
    {
        var unavailable = new List<CommandId>();
        var d = new CommandDispatcher();
        d.Register(CommandId.Save, () => Task.CompletedTask, () => false);
        var mgr = new ShortcutManager(d, () => false, onUnavailable: unavailable.Add);
        Assert.False(mgr.Process(KeyChord.Parse("Ctrl+S")));
        Assert.Equal([CommandId.Save], unavailable);
    }

    [Fact]
    public void WhileTypingADisabledShortcutStaysSilent()
    {
        var unavailable = new List<CommandId>();
        var d = new CommandDispatcher();
        d.Register(CommandId.Copy, () => Task.CompletedTask, () => false);
        var mgr = new ShortcutManager(d, () => true, onUnavailable: unavailable.Add);
        Assert.False(mgr.Process(KeyChord.Parse("Ctrl+C")));
        Assert.Empty(unavailable);
    }

    [Fact]
    public void AChordWithNoRegisteredCommandIsNotReportedAsUnavailable()
    {
        // Nothing registered is not "unavailable": it is not wired in this window at all.
        var unavailable = new List<CommandId>();
        var mgr = new ShortcutManager(new CommandDispatcher(), () => false, onUnavailable: unavailable.Add);
        Assert.False(mgr.Process(KeyChord.Parse("Ctrl+S")));
        Assert.Empty(unavailable);
    }

    [Fact]
    public void OverADialogADisabledShortcutStaysSilent()
    {
        var unavailable = new List<CommandId>();
        var d = new CommandDispatcher();
        d.Register(CommandId.Save, () => Task.CompletedTask, () => false);
        var mgr = new ShortcutManager(d, () => false, onUnavailable: unavailable.Add, isModalOpen: () => true);
        Assert.False(mgr.Process(KeyChord.Parse("Ctrl+S")));
        Assert.Empty(unavailable);
    }

    [Theory]
    [InlineData("Ctrl+S")]
    [InlineData("B")]
    public void WhileAModalIsOpen_AChordDispatchesNothing_AndWorksOnceItCloses(string chord)
    {
        int ran = 0;
        var d = new CommandDispatcher();
        d.Register(
            CommandId.Save,
            () =>
            {
                ran++;
                return Task.CompletedTask;
            }
        );
        d.Register(
            CommandId.ToolBrush,
            () =>
            {
                ran++;
                return Task.CompletedTask;
            }
        );
        bool modal = true;
        var mgr = new ShortcutManager(d, () => false, isModalOpen: () => modal);

        Assert.False(mgr.Process(KeyChord.Parse(chord)));
        Assert.Equal(0, ran);
        Assert.Equal(0, mgr.DispatchCount);

        modal = false;

        Assert.True(mgr.Process(KeyChord.Parse(chord)));
        Assert.Equal(1, ran);
    }

    [Fact]
    public void WhileTheCanvasTypes_ARefusedChordNoFieldOwns_IsSpoken()
    {
        var unavailable = new List<CommandId>();
        var d = new CommandDispatcher();
        d.Register(CommandId.Undo, () => Task.CompletedTask, () => false);
        var mgr = new ShortcutManager(d, () => true, onUnavailable: unavailable.Add, ownsRefusedKeys: () => false);

        Assert.False(mgr.Process(KeyChord.Parse("Ctrl+Z")));

        Assert.Equal([CommandId.Undo], unavailable);
    }

    [Fact]
    public void AHandlerSeesTheChordThatStartedIt_AndAMenuRowSeesNone()
    {
        var d = new CommandDispatcher();
        ShortcutManager? mgr = null;
        var seen = new List<KeyChord?>();
        d.Register(
            CommandId.ToolQuickMask,
            () =>
            {
                seen.Add(mgr!.Dispatching);
                return Task.CompletedTask;
            }
        );
        mgr = new ShortcutManager(d, () => false);

        Assert.True(mgr.Process(KeyChord.Parse("Q")));
        _ = d.InvokeAsync(CommandId.ToolQuickMask);

        Assert.Equal(new KeyChord?[] { KeyChord.Parse("Q"), null }, seen);
    }
}
