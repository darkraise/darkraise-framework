using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Input;

/// <summary>Spec §8.1: the command search is a Global command on Ctrl+F, rebindable, with its recent list in settings.</summary>
public sealed class CommandSearchShortcutTests
{
    private static ShortcutManager ManagerFor(ShortcutScope scope, ImmutableDictionary<string, string?>? overrides = null)
    {
        var dispatcher = new CommandDispatcher();
        dispatcher.Register(CommandId.CommandSearch, () => Task.CompletedTask);
        return new ShortcutManager(dispatcher, () => false, overrides, activeScope: () => scope);
    }

    [Fact]
    public void CtrlF_RunsTheSearch_InTheCanvasAndInDevelop()
    {
        Assert.True(ManagerFor(ShortcutScope.Canvas).Process(KeyChord.Parse("Ctrl+F")));
        Assert.True(ManagerFor(ShortcutScope.Develop).Process(KeyChord.Parse("Ctrl+F")));
    }

    [Fact]
    public void TheDefaultChordIsGlobal()
    {
        var binding = Assert.Single(ShortcutTable.Defaults, b => b.Command == CommandId.CommandSearch);
        Assert.Equal(KeyChord.Parse("Ctrl+F"), binding.Chord);
        Assert.Equal(ShortcutScope.Global, binding.Scope);
    }

    [Fact]
    public void TheChordIsRebindable()
    {
        var manager = ManagerFor(
            ShortcutScope.Canvas,
            ImmutableDictionary<string, string?>.Empty.Add(nameof(CommandId.CommandSearch), "Ctrl+Shift+P")
        );

        Assert.False(manager.Process(KeyChord.Parse("Ctrl+F")));
        Assert.True(manager.Process(KeyChord.Parse("Ctrl+Shift+P")));
    }

    [Fact]
    public void TheSearchIsBaseline()
    {
        Assert.True(EditorFeatureMap.IsEnabled(CommandId.CommandSearch, EditorFeatures.None));
    }

    [Fact]
    public void RecentCommandsStartEmpty_AndAnOmittedListReadsAsEmpty()
    {
        var settings = new InMemoryEditorSettingsStore().Current;
        Assert.True(settings.RecentCommands.IsEmpty);

        // What System.Text.Json assigns for a member the file omits.
        var omitted = settings with
        {
            RecentCommands = default,
        };
        Assert.False(omitted.RecentCommands.IsDefault);
        Assert.True(omitted.RecentCommands.IsEmpty);
    }

    [Fact]
    public void RecentCommandsKeepAtMostTen()
    {
        var eleven = Enumerable.Range(0, 11).Select(i => $"id{i}").ToImmutableArray();

        var settings = new InMemoryEditorSettingsStore().Current with { RecentCommands = eleven };

        Assert.Equal(EditorSettings.MaxRecentCommands, settings.RecentCommands.Length);
        Assert.Equal(10, EditorSettings.MaxRecentCommands);
        Assert.Equal(eleven.Take(10), settings.RecentCommands);
    }

    [Fact]
    public void TheHostsCommandTitlesReachTheSession()
    {
        Func<CommandId, string?> titles = id => id == CommandId.Save ? "Save" : null;
        var options = new EditorSessionOptions { Clipboard = null!, CommandTitles = titles };

        Assert.Same(titles, options.CommandTitles);
        Assert.Null(new EditorSessionOptions { Clipboard = null! }.CommandTitles);
    }
}
