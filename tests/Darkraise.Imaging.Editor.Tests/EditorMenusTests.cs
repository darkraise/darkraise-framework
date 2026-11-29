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

    [EditorFact]
    public void TheEditorBuildsItsFiveMenusAndThePanelsGroup_InOrder()
    {
        var menus = EditorMenus.Build(Source());

        Assert.Equal(["Edit", "Image", "Layer", "Select", "View", EditorMenus.PanelsMenuText], menus.Select(m => m.Text));
        Assert.All(menus, m => Assert.NotEmpty(m.Children));
    }

    [EditorFact]
    public void ThePanelsGroup_HoldsTheSevenPanelToggles_HistogramFirst()
    {
        var panels = EditorMenus.Build(Source()).Single(m => m.Text == EditorMenus.PanelsMenuText);

        Assert.Equal(
            ["Histogram", "Slices", "Layers", "History", "Color", "Properties", "Adjustments"],
            panels.Children.Select(c => c.Text)
        );
        Assert.Equal(
            [
                CommandId.TogglePanelHistogram,
                CommandId.TogglePanelSlices,
                CommandId.TogglePanelLayers,
                CommandId.TogglePanelHistory,
                CommandId.TogglePanelColor,
                CommandId.TogglePanelProperties,
                CommandId.TogglePanelAdjustments,
            ],
            panels.Children.Select(c => c.Command!.Value)
        );
    }

    [EditorFact]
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

    [EditorFact]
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

    [EditorFact]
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

    [EditorFact]
    public void AHostCommandRow_IsEnabledOnlyOnceTheHostRegistersIt()
    {
        var commands = new CommandDispatcher();
        Assert.False(Find(EditorMenus.Build(Source(commands)), "Edit", "Preferences…").IsEnabled);

        commands.Register(CommandId.Preferences, () => Task.CompletedTask);

        Assert.True(Find(EditorMenus.Build(Source(commands)), "Edit", "Preferences…").IsEnabled);
    }

    [EditorFact]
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

    [EditorFact]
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

    [EditorFact]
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

    [EditorFact]
    public async Task APanelTheFeaturesDisableIsNeverChecked()
    {
        await using var host = new EditorTestHost(features: EditorFeatures.None);
        var workspace = host.AddWorkspace();

        Assert.False(workspace.IsChecked(CommandId.TogglePanelLayers));
        Assert.False(workspace.IsChecked(CommandId.TogglePanelHistory));
        Assert.False(workspace.IsChecked(CommandId.TogglePanelColor));
        Assert.False(workspace.IsChecked(CommandId.TogglePanelProperties));
        Assert.False(workspace.IsChecked(CommandId.TogglePanelAdjustments));
    }

    private static readonly string[] Placeholders =
    [
        "Save Selection…",
        "Load Selection…",
        "Blur…",
        "Sharpen…",
        "Noise…",
        "Distort…",
    ];

    public static TheoryData<EditorFeatures> EveryFlag() => FeatureExpectations.EveryFlag();

    public static TheoryData<EditorFeatures> FeatureSets()
    {
        var data = new TheoryData<EditorFeatures> { EditorFeatures.None, EditorFeatures.All };
        foreach (var flag in FeatureExpectations.Flags)
            data.Add(flag);
        return data;
    }

    private static void AssertTidy(EditorMenuItem menu, string path)
    {
        var rows = menu.Children;
        Assert.False(rows.IsDefaultOrEmpty, $"{path} has no row");
        Assert.False(rows[0].IsSeparator, $"{path} starts with a separator");
        Assert.False(rows[^1].IsSeparator, $"{path} ends with a separator");
        for (int i = 1; i < rows.Length; i++)
            Assert.False(rows[i].IsSeparator && rows[i - 1].IsSeparator, $"{path} has two separators in a row");

        foreach (var row in rows)
        {
            if (row.IsSeparator)
                continue;
            Assert.DoesNotContain(row.Text, Placeholders);
            Assert.True(row.Command is not null || row.HasChildren, $"{path} ▸ {row.Text} has neither a command nor rows");
            if (row.HasChildren)
                AssertTidy(row, $"{path} ▸ {row.Text}");
        }
    }

    private static IEnumerable<CommandId> BoundCommands(ImmutableArray<EditorMenuItem> rows)
    {
        foreach (var row in rows)
        {
            if (row.Command is { } id)
                yield return id;
            if (!row.HasChildren)
                continue;
            foreach (var child in BoundCommands(row.Children))
                yield return child;
        }
    }

    [EditorTheory]
    [MemberData(nameof(FeatureSets))]
    public void EveryMenuIsTidy_ForAnyFeatureSet(EditorFeatures features)
    {
        var menus = EditorMenus.Build(Source(features: features));

        Assert.NotEmpty(menus);
        Assert.All(menus, m => AssertTidy(m, m.Text));
    }

    [EditorTheory]
    [MemberData(nameof(EveryFlag))]
    public void WithoutAFlag_NoRowBindsItsCommands(EditorFeatures flag)
    {
        var bound = BoundCommands(EditorMenus.Build(Source(features: FeatureExpectations.Without(flag)))).ToHashSet();

        foreach (var command in FeatureExpectations.CommandsOf(flag))
            Assert.DoesNotContain(command, bound);
    }

    [EditorFact]
    public void WithNoFeatures_TheMenusAreEditImageAndView()
    {
        var menus = EditorMenus.Build(Source(features: EditorFeatures.None));

        Assert.Equal(["Edit", "Image", "View"], menus.Select(m => m.Text));
        Assert.Equal(["Undo", "Redo", "", "Cut", "Copy", "Copy Merged", "Paste"], menus[0].Children.Select(c => c.Text));
        Assert.Equal(["Zoom In", "Zoom Out", "Fit on Screen", "Actual Pixels"], menus[2].Children.Select(c => c.Text));
        Assert.All(BoundCommands(menus), id => Assert.Contains(id, FeatureExpectations.BaselineCommands));
    }

    [EditorFact]
    public void DistortAndPerspective_FollowFreeTransformInEdit_AndLeaveLayerTransform()
    {
        var menus = EditorMenus.Build(Source());
        var edit = menus.Single(m => m.Text == "Edit").Children.Select(c => c.Text).ToList();
        var transform = menus.Single(m => m.Text == "Layer").Children.Single(c => c.Text == "Transform");

        int free = edit.IndexOf("Free Transform");
        Assert.True(free >= 0);
        Assert.Equal("Distort", edit[free + 1]);
        Assert.Equal("Perspective", edit[free + 2]);
        Assert.Equal(
            [
                CommandId.RotateLayer90Cw,
                CommandId.RotateLayer90Ccw,
                CommandId.RotateLayer180,
                CommandId.FlipLayerHorizontal,
                CommandId.FlipLayerVertical,
            ],
            BoundCommands(transform.Children)
        );
    }

    [EditorFact]
    public void ThePreferencesRow_IsBuiltOnlyWithItsFlag()
    {
        var with = EditorMenus.Build(Source(features: EditorFeatures.Preferences));
        var without = EditorMenus.Build(Source(features: FeatureExpectations.Without(EditorFeatures.Preferences)));

        Assert.Equal(CommandId.Preferences, Find(with, "Edit", "Preferences…").Command);
        Assert.DoesNotContain(CommandId.Preferences, BoundCommands(without));
    }

    [EditorFact]
    public void FromSelection_NeedsLayerMasksAndASelectionFlag()
    {
        var masksOnly = EditorMenus.Build(Source(features: EditorFeatures.LayerMasks));
        var both = EditorMenus.Build(Source(features: EditorFeatures.LayerMasks | EditorFeatures.Marquee));

        Assert.DoesNotContain(CommandId.AddLayerMaskFromSelection, BoundCommands(masksOnly));
        Assert.Contains(CommandId.AddLayerMaskRevealAll, BoundCommands(masksOnly));
        Assert.Contains(CommandId.AddLayerMaskFromSelection, BoundCommands(both));
        Assert.DoesNotContain(masksOnly, m => m.Text == "Select");
        Assert.Contains(both, m => m.Text == "Select");
    }

    [EditorFact]
    public void TheHistogramToggleFollowsTheLayersPanelFeature()
    {
        Assert.True(EditorFeatureMap.IsEnabled(CommandId.TogglePanelHistogram, EditorFeatures.LayersPanel));
        Assert.False(
            EditorFeatureMap.IsEnabled(CommandId.TogglePanelHistogram, EditorFeatures.All & ~EditorFeatures.LayersPanel)
        );
    }

    [EditorFact]
    public void Select_HasAModifySubmenu_WithTheFiveOperations()
    {
        var menus = EditorMenus.Build(Source());

        var modify = Find(menus, "Select", "Modify");

        Assert.Equal(["Feather…", "Expand…", "Contract…", "Border…", "Smooth…"], modify.Children.Select(c => c.Text));
    }
}
