using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class EditorMenusTests
{
    private static EditorMenuSource Source(
        CommandDispatcher? commands = null,
        Func<CommandId, bool>? isChecked = null,
        Func<CommandId, string?>? label = null,
        EditorFeatures features = EditorFeatures.All
    ) => new(commands ?? new CommandDispatcher(), id => id == CommandId.Undo ? "Ctrl+Z" : null, features, isChecked, label);

    private static EditorMenuItem Find(ImmutableArray<EditorMenuItem> menus, string menu, string item) =>
        menus.Single(m => m.Text == menu).Children.Single(c => c.Text == item);

    [Fact]
    public void TheEditorBuildsItsSixMenusAndThePanelsGroup_InOrder()
    {
        var menus = EditorMenus.Build(Source());

        Assert.Equal(
            ["Edit", "Image", "Layer", "Select", "Filter", "View", EditorMenus.PanelsMenuText],
            menus.Select(m => m.Text)
        );
        Assert.All(menus, m => Assert.NotEmpty(m.Children));
    }

    [Fact]
    public void ThePanelsGroup_HoldsTheFivePanelToggles()
    {
        var panels = EditorMenus.Build(Source()).Single(m => m.Text == EditorMenus.PanelsMenuText);

        Assert.Equal(["Layers", "History", "Color", "Properties", "Adjustments"], panels.Children.Select(c => c.Text));
        Assert.Equal(
            [
                CommandId.TogglePanelLayers,
                CommandId.TogglePanelHistory,
                CommandId.TogglePanelColor,
                CommandId.TogglePanelProperties,
                CommandId.TogglePanelAdjustments,
            ],
            panels.Children.Select(c => c.Command!.Value)
        );
    }

    [Fact]
    public void ARow_CarriesItsChord_ItsAvailability_AndItsCheck()
    {
        var commands = new CommandDispatcher();
        bool layersShowing = true;
        var before = EditorMenus.Build(Source(commands, id => id == CommandId.TogglePanelLayers && layersShowing));
        commands.Register(CommandId.Undo, () => Task.CompletedTask);
        layersShowing = false;
        var after = EditorMenus.Build(Source(commands, id => id == CommandId.TogglePanelLayers && layersShowing));

        Assert.Equal("Ctrl+Z", Find(before, "Edit", "Undo").ShortcutText);
        Assert.False(Find(before, "Edit", "Undo").IsEnabled);
        Assert.True(Find(after, "Edit", "Undo").IsEnabled);
        Assert.True(Find(before, EditorMenus.PanelsMenuText, "Layers").IsChecked);
        Assert.False(Find(after, EditorMenus.PanelsMenuText, "Layers").IsChecked);
        Assert.False(Find(before, "Edit", "Redo").IsChecked);
    }

    [Fact]
    public void TheLayerMaskPairsLabels_ComeFromTheSource()
    {
        var plain = EditorMenus.Build(Source());
        var live = EditorMenus.Build(
            Source(label: id =>
                id == CommandId.ToggleLayerMaskEnabled ? "Disable Layer Mask"
                : id == CommandId.ToggleLayerMaskLinked ? "Unlink"
                : null
            )
        );

        var plainMask = plain.Single(m => m.Text == "Layer").Children.Single(c => c.Text == "Layer Mask");
        var liveMask = live.Single(m => m.Text == "Layer").Children.Single(c => c.Text == "Layer Mask");
        Assert.Contains(plainMask.Children, c => c.Text == "Enable Layer Mask");
        Assert.Contains(plainMask.Children, c => c.Text == "Link");
        Assert.Contains(liveMask.Children, c => c.Text == "Disable Layer Mask" && c.Command == CommandId.ToggleLayerMaskEnabled);
        Assert.Contains(liveMask.Children, c => c.Text == "Unlink" && c.Command == CommandId.ToggleLayerMaskLinked);
    }

    [Fact]
    public void TheDevelopRows_AreLeftOut_WhenDevelopIsHidden()
    {
        var shown = EditorMenus.Build(Source()).Single(m => m.Text == "Image").Children;
        var hidden = EditorMenus
            .Build(Source(features: EditorFeatures.All & ~EditorFeatures.Develop))
            .Single(m => m.Text == "Image")
            .Children;

        Assert.Contains(shown, c => c.Command == CommandId.EnterDevelop);
        Assert.Contains(shown, c => c.Command == CommandId.CommitDevelop);
        Assert.DoesNotContain(hidden, c => c.Command is CommandId.EnterDevelop or CommandId.CommitDevelop);
        Assert.Equal(shown.Length - 2, hidden.Length);
    }

    [Fact]
    public void AHostCommandRow_IsEnabledOnlyOnceTheHostRegistersIt()
    {
        var commands = new CommandDispatcher();
        Assert.False(Find(EditorMenus.Build(Source(commands)), "Edit", "Preferences…").IsEnabled);

        commands.Register(CommandId.Preferences, () => Task.CompletedTask);

        Assert.True(Find(EditorMenus.Build(Source(commands)), "Edit", "Preferences…").IsEnabled);
    }

    [Fact]
    public void Project_RendersACheckAsTheCheckIcon_AndBindsOnlyRegisteredCommands()
    {
        var commands = new CommandDispatcher();
        commands.Register(CommandId.TogglePanelLayers, () => Task.CompletedTask);
        var panels = EditorMenus
            .Build(Source(commands, id => id == CommandId.TogglePanelLayers))
            .Single(m => m.Text == EditorMenus.PanelsMenuText);

        var item = EditorMenus.Project(panels, commands);

        var layers = item.Children.Single(c => c.Text == "Layers");
        var history = item.Children.Single(c => c.Text == "History");
        Assert.Equal(IconKind.Check, layers.Icon);
        Assert.Null(history.Icon);
        Assert.NotNull(layers.Command);
        Assert.Null(history.Command);
    }

    [Fact]
    public void Refresh_RewritesALiveLabelAndItsAvailability_ButSkipsARowWhoseTextMoved()
    {
        var commands = new CommandDispatcher();
        var items = EditorMenus.Build(Source(commands)).Select(m => EditorMenus.Project(m, commands)).ToList();
        commands.Register(CommandId.ToggleLayerMaskEnabled, () => Task.CompletedTask);
        commands.Register(CommandId.Undo, () => Task.CompletedTask);
        items[0].Children[0].Text = "Something Else";
        var fresh = EditorMenus.Build(
            Source(commands, label: id => id == CommandId.ToggleLayerMaskEnabled ? "Disable Layer Mask" : null)
        );

        EditorMenus.Refresh(fresh, items, commands);

        var mask = items.Single(i => i.Text == "Layer").Children.Single(c => c.Text == "Layer Mask");
        var toggle = mask.Children.Single(c => c.Text == "Disable Layer Mask");
        Assert.True(toggle.IsEnabled);
        Assert.NotNull(toggle.Command);
        Assert.Equal("Something Else", items[0].Children[0].Text);
        Assert.False(items[0].Children[0].IsEnabled);
    }

    [Fact]
    public async Task BuildingFromAWorkspace_ReadsItsPanelsAndItsDevelop()
    {
        await using var shown = new EditorTestHost();
        await using var hidden = new EditorTestHost(features: EditorFeatures.All & ~EditorFeatures.Develop);
        var withDevelop = shown.AddWorkspace();
        var withoutDevelop = hidden.AddWorkspace();

        var menus = EditorMenus.Build(withDevelop, _ => null);
        var plain = EditorMenus.Build(withoutDevelop, _ => null);

        Assert.Equal(
            withDevelop.IsChecked(CommandId.TogglePanelLayers),
            Find(menus, EditorMenus.PanelsMenuText, "Layers").IsChecked
        );
        Assert.True(Find(menus, EditorMenus.PanelsMenuText, "Layers").IsEnabled);
        Assert.Contains(menus.Single(m => m.Text == "Image").Children, c => c.Command == CommandId.EnterDevelop);
        Assert.DoesNotContain(plain.Single(m => m.Text == "Image").Children, c => c.Command == CommandId.EnterDevelop);
    }
}
