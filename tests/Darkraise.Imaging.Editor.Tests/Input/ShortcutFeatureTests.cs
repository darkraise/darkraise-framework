using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Input;

/// <summary>Spec §4 item 5: a disabled command's chord is not in the map, so its key is not handled.</summary>
public sealed class ShortcutFeatureTests
{
    public static TheoryData<EditorFeatures> EveryFlag() => FeatureExpectations.EveryFlag();

    // Every id bound and every scope live, so only the shortcut filter can stop a chord.
    private static ShortcutManager ManagerFor(EditorFeatures features, ImmutableDictionary<string, string?>? overrides = null)
    {
        var dispatcher = new CommandDispatcher();
        foreach (var command in Enum.GetValues<CommandId>())
            dispatcher.Register(command, () => Task.CompletedTask);
        return new ShortcutManager(
            dispatcher,
            () => false,
            overrides,
            activeScope: () => ShortcutScope.Canvas | ShortcutScope.Develop,
            isEnabled: id => EditorFeatureMap.IsEnabled(id, features)
        );
    }

    [Theory]
    [MemberData(nameof(EveryFlag))]
    public void AFlagsChordsAreHandledWithIt_AndNotWithoutIt(EditorFeatures flag)
    {
        var with = ManagerFor(flag);
        var without = ManagerFor(FeatureExpectations.Without(flag));

        foreach (var command in FeatureExpectations.CommandsOf(flag))
        {
            Assert.DoesNotContain(without.Effective, e => e.Binding.Command == command);
            if (ShortcutResolver.DefaultChordFor(command) is not { } chord)
                continue;
            Assert.True(with.Process(chord), $"{command}'s chord is not handled with only {flag}");
            Assert.False(without.Process(chord), $"{command}'s chord is handled without {flag}");
        }
        Assert.Equal(0, without.DispatchCount);
    }

    [Fact]
    public void WithNoFeatures_OnlyBaselineCommandsHaveAChord()
    {
        var manager = ManagerFor(EditorFeatures.None);
        var bound = manager.Effective.Select(e => e.Binding.Command).ToArray();

        Assert.All(bound, id => Assert.Contains(id, FeatureExpectations.BaselineCommands));
        Assert.Contains(CommandId.Undo, bound);
        Assert.Contains(CommandId.ToolMove, bound);
        Assert.False(manager.Process(KeyChord.Parse("B")));
        Assert.True(manager.Process(KeyChord.Parse("Ctrl+Z")));
    }

    [Fact]
    public void AnOverrideForADisabledCommand_ClaimsNoChord()
    {
        var overrides = ImmutableDictionary<string, string?>.Empty.Add(nameof(CommandId.ToolBrush), "Ctrl+Z");

        var unfiltered = ShortcutResolver.Resolve(overrides);
        var filtered = ShortcutResolver.Resolve(overrides, id => id != CommandId.ToolBrush);

        Assert.DoesNotContain(unfiltered, e => e.Binding.Command == CommandId.Undo);
        Assert.DoesNotContain(filtered, e => e.Binding.Command == CommandId.ToolBrush);
        Assert.Equal(KeyChord.Parse("Ctrl+Z"), filtered.Single(e => e.Binding.Command == CommandId.Undo).Binding.Chord);
    }

    [Fact]
    public void AReload_KeepsTheFilter()
    {
        var manager = ManagerFor(EditorFeatures.None);

        manager.Reload(ImmutableDictionary<string, string?>.Empty.Add(nameof(CommandId.ToolBrush), "Ctrl+Shift+B"));

        Assert.DoesNotContain(manager.Effective, e => e.Binding.Command == CommandId.ToolBrush);
        Assert.False(manager.Process(KeyChord.Parse("Ctrl+Shift+B")));
    }
}
