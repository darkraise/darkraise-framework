using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class FileBrowserViewTests
{
    public FileBrowserViewTests() => ThemeManager.Initialize();

    private static IEnumerable<Control> Descendants(Control c)
    {
        if (c is not ContainerControl cc)
            yield break;
        foreach (var child in cc.Children)
        {
            yield return child;
            foreach (var g in Descendants(child))
                yield return g;
        }
    }

    [Fact]
    public void Layout_TopBarSpansWidth_NavPaneBelowOnLeft_ListFillsRight()
    {
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        view.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(view);
        view.ArrangeOverride(new Rectangle(0, 0, 720, 560));

        var topBar = view.Children[0]; // top bar is added first
        var navPane = view.Children.First(c => c.Width == 170); // the nav pane is the only 170-wide pane
        var list = Descendants(view).OfType<ListBox>().Single();

        // Top bar: full width, at the very top.
        Assert.Equal(0, topBar.Y);
        Assert.Equal(720, topBar.Width);

        // Nav pane: below the top bar, left column.
        Assert.True(navPane.Y >= topBar.Height, $"navPane.Y={navPane.Y}, topBar.H={topBar.Height}");
        Assert.Equal(0, navPane.X);

        // List: nested in the centre host, to the right of the nav pane.
        Assert.True(list.X + (list.Parent?.X ?? 0) >= navPane.Width, $"list.X={list.X}, navPane.W={navPane.Width}");
    }

    [Fact]
    public void NewFolderButton_DisabledAtDrivesView_EnabledInADirectory()
    {
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);

        view.SeedForTest(null, selectedIndex: -1, typedName: ""); // drives ("This PC") view
        Assert.False(view.NewFolderButtonForTest.Enabled);

        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            view.SeedForTest(dir, selectedIndex: -1, typedName: "");
            Assert.True(view.NewFolderButtonForTest.Enabled);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void NavPane_SelectsShortcutForCurrentDirectory_AndClearsAtDrivesView()
    {
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        var paths = view.NavPathsForTest;
        if (paths.Count == 0)
            return; // no quick-access folders or ready drives on this machine — nothing to assert

        // Seeding the current dir to a shortcut's own folder selects that shortcut (most-specific match).
        view.SeedForTest(paths[0], selectedIndex: -1, typedName: "");
        Assert.Equal(0, view.SelectedNavIndexForTest());

        // At the drives ("This PC") view there is no current directory, so nothing is selected.
        view.SeedForTest(null, selectedIndex: -1, typedName: "");
        Assert.Equal(-1, view.SelectedNavIndexForTest());
    }

    [Fact]
    public void PreviewPane_HiddenWhenNarrow_VisibleWhenWide()
    {
        var v = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        v.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(v);

        v.ArrangeOverride(new Rectangle(0, 0, 820, 560));
        Assert.True(v.PreviewPaneForTest!.Visible, "preview should show at 820 wide");

        v.ArrangeOverride(new Rectangle(0, 0, 500, 560));
        Assert.False(v.PreviewPaneForTest!.Visible, "preview should hide at 500 wide");
    }

    [Fact]
    public void FolderMode_HasNoPreviewPane()
    {
        var v = new FileBrowserView(FileBrowserMode.Folder, null, null, null);
        Assert.Null(v.PreviewPaneForTest);
    }

    [Fact]
    public void SeedAndResolve_Open_ReturnsTypedExistingFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "doc.txt");
            File.WriteAllText(file, "x");

            var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null);
            view.SeedForTest(dir, selectedIndex: -1, typedName: "doc.txt");

            Assert.Equal(file, view.ResolveResultForTest());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Search_FiltersTheListing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "apple.txt"), "x");
            File.WriteAllText(Path.Combine(dir, "banana.txt"), "x");

            var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null);
            view.SeedForTest(dir, selectedIndex: -1, typedName: "");
            // Before search: both files present (plus the ".." entry).
            Assert.Contains(view.EntriesForTest, e => e.Name == "apple.txt");
            Assert.Contains(view.EntriesForTest, e => e.Name == "banana.txt");

            view.SetSearchForTest("app");
            Assert.Contains(view.EntriesForTest, e => e.Name == "apple.txt");
            Assert.DoesNotContain(view.EntriesForTest, e => e.Name == "banana.txt");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void NewFolderAndEmptyIcons_ColorTracksLiveThemeSwitch_NotSnapshotAtConstruction()
    {
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        var folderIcon = Descendants(view).OfType<Icon>().Single(i => i.Kind == IconKind.FolderPlus);
        var emptyIcon = Descendants(view).OfType<Icon>().Single(i => i.Kind == IconKind.Inbox);

        try
        {
            // Swapping the theme moves Primary.Base and ForegroundSubtle — a raw ColorOverride
            // snapshotted at construction (the Dark default) would keep the old value.
            ThemeManager.SetTheme(AppTheme.Light);

            Assert.Equal(ThemeManager.Current.Primary.Base, folderIcon.ResolveIconColor());
            Assert.Equal(ThemeManager.Current.ForegroundSubtle, emptyIcon.ResolveIconColor());
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void PreviewIcon_MutedBranch_HasNoRawOverride_AndTracksLiveThemeSwitch()
    {
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        // The constructor's Refresh() already calls UpdatePreview(null) — the muted early-return branch.
        var icon = Descendants(view).OfType<Icon>().Single(i => i.IconSize == 72);

        Assert.Null(icon.ColorOverride);
        Assert.Equal(ThemeColor.Muted, icon.Color);

        try
        {
            ThemeManager.SetTheme(AppTheme.Light);
            Assert.Equal(ThemeManager.Current.ForegroundMuted, icon.ResolveIconColor());
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void PreviewIcon_TypeBranchThenMutedBranch_OverrideStaysConsistent()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "doc.txt"), "x");

            var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null);
            var icon = Descendants(view).OfType<Icon>().Single(i => i.IconSize == 72);

            // Select the file: the type branch (FileIconMap) sets a raw, sanctioned ColorOverride.
            int idx = view.EntriesForTest.ToList().FindIndex(e => e.Name == "doc.txt");
            view.SeedForTest(dir, selectedIndex: idx, typedName: "");
            Assert.NotNull(icon.ColorOverride);

            // Back to the drives view: the muted branch must null the override so the role wins again.
            view.SeedForTest(null, selectedIndex: -1, typedName: "");
            Assert.Null(icon.ColorOverride);
            Assert.Equal(ThemeColor.Muted, icon.Color);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
