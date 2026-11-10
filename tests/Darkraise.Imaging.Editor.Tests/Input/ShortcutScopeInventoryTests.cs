// tests/Darkraise.Imaging.Editor.Tests/Input/ShortcutScopeInventoryTests.cs
using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Input;

/// <summary>
/// Every default binding, and whether it fires in Canvas and in Develop. This is an INVENTORY, not a
/// spot check: making ShortcutManager read scope changes routing for the whole table at once, and a
/// test that sampled a few bindings would let the rest change unnoticed.
/// </summary>
public sealed class ShortcutScopeInventoryTests
{
    // Keyed on the INDEX, not on the chord. KeyChord is a plain readonly record struct with no custom
    // ToString, so a chord key would be compiler-generated text -- and a lookup by it would throw the
    // moment two bindings ever shared a chord, which is a table mistake this test should REPORT rather
    // than crash on.
    public static TheoryData<int> EveryDefaultBinding()
    {
        var data = new TheoryData<int>();
        for (int i = 0; i < ShortcutTable.Defaults.Length; i++)
            data.Add(i);
        return data;
    }

    [Theory]
    [MemberData(nameof(EveryDefaultBinding))]
    public void EveryBinding_FiresExactlyWhereItsScopeSays(int index)
    {
        var binding = ShortcutTable.Defaults[index];

        foreach (var mode in new[] { ShortcutScope.Canvas, ShortcutScope.Develop })
        {
            bool expected = (binding.Scope & ShortcutScope.Global) != 0 || (binding.Scope & mode) != 0;
            Assert.True(
                expected == Fires(binding.Chord, mode),
                $"{KeyChordText.Format(binding.Chord)} ({binding.Command}, scope {binding.Scope}) "
                    + $"should {(expected ? "fire" : "be refused")} in {mode} and did not"
            );
        }
    }

    // The table is an index keyed on chord (ShortcutManager.Reload writes _index[e.Binding.Chord]), so
    // a duplicate silently loses one binding. Asserted here because the theory above walks by index and
    // would otherwise pass while a shadowed binding was unreachable in every mode.
    [Fact]
    public void NoTwoDefaultBindings_ShareAChord()
    {
        var duplicates = ShortcutTable
            .Defaults.GroupBy(b => b.Chord)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key} held by {string.Join(", ", g.Select(b => b.Command))}")
            .ToList();
        Assert.Empty(duplicates);
    }

    [Fact]
    public void EveryGlobalBinding_FiresInBothModes()
    {
        foreach (var b in ShortcutTable.Defaults.Where(b => (b.Scope & ShortcutScope.Global) != 0))
        {
            Assert.True(Fires(b.Chord, ShortcutScope.Canvas), $"{b.Chord} died in Canvas");
            Assert.True(Fires(b.Chord, ShortcutScope.Develop), $"{b.Chord} died in Develop");
        }
    }

    // Tool keys reach the dispatcher in Develop, where the hold rule refuses every tool but the three Develop's rail
    // shows and says why (spec §3.1); before v0.39 they died silently on scope.
    [Fact]
    public void ToolKeys_InDevelop_AreRefusedByTheHoldRule_AndSaySo()
    {
        var unavailable = new List<CommandId>();
        var dispatcher = new CommandDispatcher(
            onUnavailable: unavailable.Add,
            gate: id =>
                CommandHoldPolicy.Verdict(id, DocumentHold.Develop) == HoldVerdict.Allow
                    ? GateAnswer.Allow
                    : GateAnswer.Refuse("in Develop")
        );
        foreach (var id in Enum.GetValues<CommandId>())
            dispatcher.Register(id, () => Task.CompletedTask);
        var manager = new ShortcutManager(
            dispatcher,
            () => false,
            activeScope: () => ShortcutScope.Develop,
            onUnavailable: unavailable.Add
        );

        Assert.False(manager.Process(KeyChord.Parse("B")));
        Assert.True(manager.Process(KeyChord.Parse("H")));
        Assert.Equal([CommandId.ToolBrush], unavailable);
    }

    // Global rows fire in every mode by definition, so this is the whole file/edit/selection/zoom/
    // layer/view keyboard, which doc 12's D30 paragraph says stays live in the Develop view.
    private static readonly string[] GlobalChords =
    [
        "Ctrl+N",
        "Ctrl+O",
        "Ctrl+S",
        "Ctrl+Shift+S",
        "Ctrl+W",
        "Ctrl+Z",
        "Ctrl+Shift+Z",
        "Ctrl+Alt+Z",
        "Ctrl+Y",
        "Ctrl+X",
        "Ctrl+C",
        "Ctrl+Shift+C",
        "Ctrl+V",
        "Ctrl+D",
        "Ctrl+A",
        "Ctrl+Shift+D",
        "Ctrl+Shift+I",
        "Shift+F6",
        "Ctrl+0",
        "Ctrl+1",
        "Ctrl++",
        "Ctrl+-",
        "Ctrl+H",
        "Ctrl+K",
        "Ctrl+F",
        "Ctrl+;",
        "Ctrl+'",
        "Ctrl+E",
        "Ctrl+Shift+E",
        "Ctrl+J",
        "Ctrl+G",
        "Ctrl+Shift+G",
        "Ctrl+Shift+N",
        "Alt+1",
        "Alt+2",
        "Alt+3",
        "Alt+4",
    ];

    /// <summary>
    /// The Develop keyboard, WRITTEN DOWN rather than derived — the one assertion in this file that a
    /// scope edit in <see cref="ShortcutTable"/> cannot move with it.
    ///
    /// <para><b>Why this exists next to a theory that looks like it already covers it.</b>
    /// <see cref="EveryBinding_FiresExactlyWhereItsScopeSays"/> reads its expectation out of the very
    /// <c>Scope</c> field <see cref="ShortcutManager.Process"/> reads, so it pins the manager's RULE and
    /// not the ROUTING: change a binding's scope in the table and the expectation changes with it, and
    /// the theory stays green while a chord a person relies on quietly stops working. That is not
    /// hypothetical — it is how Space-pan was taken out of Develop when scope was first enforced, in a
    /// release whose own design doc names it as staying live. A list this test has to be edited by hand
    /// makes a scope change argue for itself.</para>
    ///
    /// <para>Doc 12's D30 paragraph also promises Develop bindings for Z, H, W and Y. The table has
    /// never carried them, v0.19 does not claim them, and they are tracked separately — this asserts
    /// what SHIPS, so adding one has to fail here and be answered deliberately.</para>
    /// </summary>
    [Fact]
    public void ExactlyTheseChords_AreLiveInDevelop()
    {
        string[] expected =
        [
            .. GlobalChords,
            "\\", // before/after compare (spec 4.4)
            "R", // crop mode (v0.36 spec 3.5)
            "O", // clipping overlay (redesign spec 7.4)
            "Space", // held pan -- navigation, not an editor single-key (doc 12 D30)
            // Every tool chord reaches the hold rule in Develop, which runs C, H and Z and refuses the rest (spec §3.1).
            "V",
            "M",
            "L",
            "W",
            "C",
            "B",
            "E",
            "S",
            "J",
            "T",
            "G",
            "I",
            "U",
            "Q",
            "H",
            "Z",
            "K",
        ];

        var live = ShortcutTable
            .Defaults.Where(b => Fires(b.Chord, ShortcutScope.Develop))
            .Select(b => KeyChordText.Format(b.Chord))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(expected.Select(c => KeyChordText.Format(KeyChord.Parse(c))).Order(StringComparer.Ordinal), live);
    }

    /// <summary>
    /// Presses one chord against a manager that is in <paramref name="mode"/> and nothing else: no text
    /// field has focus, no capture is held, and EVERY command is registered and runnable, so scope is
    /// the only reason a chord here can be refused. DispatchCount is asserted alongside the return
    /// value because a scope drop must not count as a dispatch — the two GuiVerify checks that wait on
    /// that counter would start passing for chords that never ran.
    /// </summary>
    private static bool Fires(KeyChord chord, ShortcutScope mode)
    {
        var dispatcher = new CommandDispatcher();
        foreach (var id in Enum.GetValues<CommandId>())
            dispatcher.Register(id, () => Task.CompletedTask);
        var manager = new ShortcutManager(dispatcher, () => false, activeScope: () => mode);

        bool handled = manager.Process(chord);
        Assert.Equal(handled ? 1 : 0, manager.DispatchCount);
        return handled;
    }
}
