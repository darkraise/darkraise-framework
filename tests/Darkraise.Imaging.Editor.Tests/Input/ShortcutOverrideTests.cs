using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Input;

/// <summary>
/// FR-UI-11's remapping, made real. <see cref="ShortcutManager"/>'s constructor has accepted an override
/// map since Stage 8 and <c>ShellWindowBuilder</c> never passed one, so the map the Preferences ▸
/// Shortcuts page persists reached the running application nowhere.
///
/// <para>
/// <b>Every test asserts the OLD chord stops working, not only that the new one starts.</b> An
/// implementation that added a binding without removing the one it replaced passes the positive half
/// and leaves the user with a command on two keys — and, worse, leaves whatever used to own the new
/// chord silently displaced or not, depending on dictionary order.
/// </para>
/// </summary>
public sealed class ShortcutOverrideTests
{
    private sealed record Harness(
        ShortcutManager Manager,
        CommandDispatcher Dispatcher,
        List<CommandId> Invoked
    );

    private static Harness NewManager(
        ImmutableDictionary<string, string?>? overrides = null,
        params CommandId[] register
    )
    {
        var invoked = new List<CommandId>();
        var dispatcher = new CommandDispatcher();
        foreach (var id in register)
        {
            var captured = id;
            dispatcher.Register(
                captured,
                () =>
                {
                    invoked.Add(captured);
                    return Task.CompletedTask;
                }
            );
        }

        return new Harness(
            new ShortcutManager(dispatcher, () => false, overrides),
            dispatcher,
            invoked
        );
    }

    private static ImmutableDictionary<string, string?> Map(
        params (CommandId Command, string? Chord)[] rows
    ) => rows.ToImmutableDictionary(r => r.Command.ToString(), r => r.Chord);

    [Fact]
    public void AnOverride_MovesTheCommandToTheNewChord()
    {
        var h = NewManager(Map((CommandId.ToolBrush, "F8")), CommandId.ToolBrush);

        Assert.True(h.Manager.Process(KeyChord.Parse("F8")));
        Assert.Equal([CommandId.ToolBrush], h.Invoked);
    }

    /// <summary>
    /// The half that catches an implementation that adds without removing. Written as its own test
    /// rather than an extra line above so the failure names the defect.
    /// </summary>
    [Fact]
    public void AnOverride_LeavesTheOldChordDead()
    {
        var h = NewManager(Map((CommandId.ToolBrush, "F8")), CommandId.ToolBrush);

        Assert.False(h.Manager.Process(KeyChord.Parse("B")));
        Assert.Empty(h.Invoked);
    }

    /// <summary>
    /// The resolver's own rule, asserted through the manager because that is where a person feels it:
    /// an override claims its chord first, so the command that shipped with that chord is displaced and
    /// left unbound rather than quietly winning by table order.
    /// </summary>
    [Fact]
    public void AnOverride_OntoAnotherCommandsChord_DisplacesIt()
    {
        var h = NewManager(
            Map((CommandId.ToolBrush, "E")),
            CommandId.ToolBrush,
            CommandId.ToolEraser
        );

        Assert.True(h.Manager.Process(KeyChord.Parse("E")));
        Assert.Equal([CommandId.ToolBrush], h.Invoked);
    }

    [Fact]
    public void AnExplicitUnbind_LeavesTheCommandOnNoChordAtAll()
    {
        var h = NewManager(Map((CommandId.ToolBrush, null)), CommandId.ToolBrush);

        Assert.False(h.Manager.Process(KeyChord.Parse("B")));
        Assert.Empty(h.Invoked);
        Assert.DoesNotContain(h.Manager.Effective, e => e.Binding.Command == CommandId.ToolBrush);
    }

    /// <summary>
    /// <see cref="ShortcutManager"/>'s own constructor doc has promised this since Stage 8: one bad row
    /// must not disable the whole table. A hand-edited settings file is exactly where a bad row comes
    /// from.
    /// </summary>
    [Fact]
    public void AMalformedOverride_IsIgnored_AndTheRestOfTheTableStillWorks()
    {
        var h = NewManager(
            Map((CommandId.ToolBrush, "not a chord")),
            CommandId.ToolBrush,
            CommandId.ToolEraser
        );

        Assert.True(h.Manager.Process(KeyChord.Parse("B")));
        Assert.True(h.Manager.Process(KeyChord.Parse("E")));
        Assert.Equal([CommandId.ToolBrush, CommandId.ToolEraser], h.Invoked);
    }

    /// <summary>
    /// The live re-apply. A rebind has to take effect on the running application rather than at the
    /// next launch, or the editor's own conflict warnings describe a map that is not the one running —
    /// which is worse than no warning.
    /// </summary>
    [Fact]
    public void Reload_MovesTheCommandAgain_AndFreesTheChordItLeft()
    {
        var h = NewManager(Map((CommandId.ToolBrush, "F8")), CommandId.ToolBrush);
        Assert.True(h.Manager.Process(KeyChord.Parse("F8")));

        h.Manager.Reload(Map((CommandId.ToolBrush, "F9")));

        Assert.True(h.Manager.Process(KeyChord.Parse("F9")));
        Assert.False(h.Manager.Process(KeyChord.Parse("F8")));
        Assert.Equal([CommandId.ToolBrush, CommandId.ToolBrush], h.Invoked);
    }

    /// <summary>
    /// Reloading back to no overrides has to restore the shipped defaults exactly — that is what the
    /// Shortcuts page's "reset all" does, and a reload that merged instead of replacing would leave the
    /// user unable to undo their own remapping.
    /// </summary>
    [Fact]
    public void Reload_WithNoOverrides_RestoresTheDefaults()
    {
        var h = NewManager(Map((CommandId.ToolBrush, "F8")), CommandId.ToolBrush);

        h.Manager.Reload(null);

        Assert.True(h.Manager.Process(KeyChord.Parse("B")));
        Assert.False(h.Manager.Process(KeyChord.Parse("F8")));
        Assert.Equal([CommandId.ToolBrush], h.Invoked);
    }

    /// <summary>
    /// <see cref="ShortcutManager.Effective"/> feeds the menu bar's shortcut hints and the cheat sheet,
    /// so a reload that refreshed dispatch without refreshing the list would leave both showing chords
    /// that no longer fire.
    /// </summary>
    [Fact]
    public void Reload_RefreshesEffective_NotJustDispatch()
    {
        var h = NewManager(register: CommandId.ToolBrush);
        Assert.Equal(
            KeyChord.Parse("B"),
            h.Manager.Effective.Single(e => e.Binding.Command == CommandId.ToolBrush).Binding.Chord
        );

        h.Manager.Reload(Map((CommandId.ToolBrush, "F8")));

        var entry = h.Manager.Effective.Single(e => e.Binding.Command == CommandId.ToolBrush);
        Assert.Equal(KeyChord.Parse("F8"), entry.Binding.Chord);
        Assert.True(entry.IsUserOverride);
    }
}
