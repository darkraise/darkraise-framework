using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §5.4: the layout button, its menu and the Manage layouts list.</summary>
public sealed class LayoutMenuViewTests
{
    private static T? Find<T>(Control root, string name)
        where T : Control
    {
        if (root is T match && root.Name == name)
            return match;
        if (root is ContainerControl container)
            foreach (var child in container.Children)
                if (Find<T>(child, name) is { } found)
                    return found;
        return null;
    }

    [EditorFact]
    public async Task TheMenuListsTheLayoutsWithTheActiveChecked_ThenItsActions()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        var menu = LayoutMenuView.BuildMenu(workspace);

        Assert.Equal(
            [
                "Painting",
                "Retouch",
                "Develop",
                "Compact (panels as icons)",
                "",
                "Save current layout…",
                "Reset Painting",
                "Manage layouts…",
            ],
            menu.Items.Select(i => i.Text)
        );
        Assert.Equal([true, false, false, false], menu.Items.Take(4).Select(i => i.IsChecked));
        Assert.Equal(["Alt+1", "Alt+2", "Alt+3", "Alt+4"], menu.Items.Take(4).Select(i => i.ShortcutText));
        Assert.True(menu.Items[4].IsSeparator);
        Assert.False(menu.Items[^1].IsEnabled);
    }

    [EditorFact]
    public async Task PickingALayout_PutsItOnScreen()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        LayoutMenuView.BuildMenu(workspace).Items[1].Command!.Execute(null);

        Assert.Equal(LayoutLibrary.Retouch, h.Settings.Current.ActiveLayout);
        Assert.Same(workspace.Panels.HistogramGroup, workspace.Panels.Groups.Children[0]);
        Assert.Same(workspace.Panels.LayersGroup, workspace.Panels.Groups.Children[1]);
    }

    [EditorFact]
    public async Task AnOwnLayout_FollowsTheBuiltInsWithoutAChord_AndOffersNoReset()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.SaveLayoutAs("Mine");

        var menu = LayoutMenuView.BuildMenu(workspace);

        var mine = menu.Items[4];
        Assert.Equal("Mine", mine.Text);
        Assert.True(mine.IsChecked);
        Assert.Null(mine.ShortcutText);
        Assert.DoesNotContain(menu.Items, i => i.Text.StartsWith("Reset", StringComparison.Ordinal));
        Assert.True(menu.Items[^1].IsEnabled);
    }

    [EditorFact]
    public async Task ResetNamesTheActiveBuiltIn_AndRestoresIt()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.ApplyLayout(LayoutLibrary.Retouch);
        workspace.Panels.ColorGroup.IsOpen = true;

        var reset = LayoutMenuView.BuildMenu(workspace).Items.Single(i => i.Text == "Reset Retouch");
        reset.Command!.Execute(null);

        Assert.False(h.Settings.Current.Layouts.ContainsKey(LayoutLibrary.Retouch));
        Assert.False(workspace.Panels.ColorGroup.IsOpen);
    }

    [EditorFact]
    public async Task AReboundLayoutKey_IsTheOneTheMenuShows()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        h.Settings.Update(s => s with { Shortcuts = s.Shortcuts.SetItem(nameof(CommandId.ApplyLayout2), "Ctrl+Alt+2") });

        Assert.Equal("Ctrl+Alt+2", LayoutMenuView.BuildMenu(workspace).Items[1].ShortcutText);
    }

    [EditorFact]
    public async Task TheManageList_DeletesAnOwnLayout_AndSaysWhenNoneAreLeft()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.SaveLayoutAs("Mine");
        var list = LayoutMenuView.BuildManageList(workspace, ask: null);
        Assert.NotNull(Find<Button>(list, LayoutMenuView.RenameButtonName("Mine")));

        Find<Button>(list, LayoutMenuView.DeleteButtonName("Mine"))!.PerformClick();

        Assert.Empty(workspace.Layouts.UserNames);
        Assert.Equal(LayoutLibrary.Painting, h.Settings.Current.ActiveLayout);
        var empty = Assert.IsType<Label>(Assert.Single(list.Children));
        Assert.Equal(LayoutMenuView.NoLayoutsText, empty.Text);
    }

    [EditorFact]
    public async Task TheManageList_RenamesAnOwnLayout_ThroughThePrompt()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.SaveLayoutAs("Mine");
        string? title = null;
        string? initial = null;
        var list = LayoutMenuView.BuildManageList(
            workspace,
            ask: prompt =>
            {
                title = prompt.Title;
                initial = prompt.Text;
                prompt.Text = "Ours";
                return Task.FromResult(true);
            }
        );

        Find<Button>(list, LayoutMenuView.RenameButtonName("Mine"))!.PerformClick();

        Assert.Equal("Rename Layout", title);
        Assert.Equal("Mine", initial);
        Assert.Equal(["Ours"], workspace.Layouts.UserNames);
        Assert.Equal("Ours", h.Settings.Current.ActiveLayout);
        Assert.NotNull(Find<Button>(list, LayoutMenuView.RenameButtonName("Ours")));
        Assert.Null(Find<Button>(list, LayoutMenuView.RenameButtonName("Mine")));
    }

    [EditorFact]
    public async Task ACancelledRenamePrompt_LeavesTheLayoutAsItWas()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.SaveLayoutAs("Mine");
        var list = LayoutMenuView.BuildManageList(
            workspace,
            ask: prompt =>
            {
                prompt.Text = "Ours";
                return Task.FromResult(false);
            }
        );

        Find<Button>(list, LayoutMenuView.RenameButtonName("Mine"))!.PerformClick();

        Assert.Equal(["Mine"], workspace.Layouts.UserNames);
        Assert.Equal("Mine", h.Settings.Current.ActiveLayout);
        Assert.NotNull(Find<Button>(list, LayoutMenuView.RenameButtonName("Mine")));
    }

    [EditorFact]
    public async Task TheOptionsStripCarriesASquareLayoutButton_ThroughEveryRebuild()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var item = Assert.IsAssignableFrom<Control>(Find<Control>(workspace.Options.Root, LayoutMenuView.StripItemName));
        var button = Find<Button>(item, LayoutMenuView.ButtonName)!;
        Assert.Equal(EditorMetrics.IconButton, button.Width);
        Assert.Equal(EditorMetrics.IconButton, button.Height);

        workspace.Tools.Select(ToolId.Brush);
        workspace.Tools.Select(ToolId.Move);

        Assert.Same(workspace.Options.Root, item.Parent);
        Assert.Same(item, Find<Control>(workspace.Options.Root, LayoutMenuView.StripItemName));
        Assert.Same(button, Find<Button>(item, LayoutMenuView.ButtonName));
    }
}
