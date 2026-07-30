using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// The item context menu's shape: the six commands the user picked (Rename, Delete, Cut, Copy, Copy
/// path, Copy name), no Open/Open-location, Rename disabled across a multi-selection. Menus are built
/// headlessly without executing any command, mirroring <see cref="ListBoxContextMenuTests"/>.
/// </summary>
[Collection("ThemeManager")]
public class FileBrowserContextMenuTests : IDisposable
{
    private readonly List<string> _tempDirs = [];
    private readonly List<FileBrowserView> _views = [];

    public FileBrowserContextMenuTests() => ThemeManager.Initialize();

    public void Dispose()
    {
        foreach (var view in _views)
            view.Dispose();
        foreach (var dir in _tempDirs)
            Directory.Delete(dir, recursive: true);
    }

    private string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_ctxmenu_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private FileBrowserView OpenViewWithOneFile()
    {
        var dir = NewTempDir();
        File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
        var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null);
        _views.Add(view);
        return view;
    }

    private FileBrowserView OpenViewWithTwoFilesSelected()
    {
        var dir = NewTempDir();
        File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
        File.WriteAllText(Path.Combine(dir, "b.txt"), "x");
        var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null, multiSelect: true);
        _views.Add(view);
        // [0]="..", [1]=a.txt, [2]=b.txt
        view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false);
        view.ListForTest.SelectFromClickForTest(2, ctrl: true, shift: false);
        return view;
    }

    [Fact]
    public void ItemMenu_ListsTheSixCommandsAndNoOpen()
    {
        var view = OpenViewWithOneFile();
        var menu = view.BuildItemContextMenuForTest(row: 1); // row 0 is ".."

        var labels = menu!.Items.Where(i => !i.IsSeparator).Select(i => i.Text).ToList();

        Assert.Equal(["Rename", "Delete", "Cut", "Copy", "Copy path", "Copy name"], labels);
        Assert.DoesNotContain("Open", labels);
    }

    [Fact]
    public void ItemMenu_IsNullForTheParentRow()
    {
        var view = OpenViewWithOneFile();

        Assert.Null(view.BuildItemContextMenuForTest(row: 0)); // ".."
    }

    [Fact]
    public void ItemMenu_DisablesRenameForAMultiSelection()
    {
        var view = OpenViewWithTwoFilesSelected();
        var menu = view.BuildItemContextMenuForTest(row: 1);

        var rename = menu!.Items.First(i => i.Text == "Rename");

        Assert.False(rename.IsEnabled);
    }

    [Fact]
    public void ItemMenu_EnablesRenameForASingleSelection()
    {
        var view = OpenViewWithOneFile();
        var menu = view.BuildItemContextMenuForTest(row: 1);

        var rename = menu!.Items.First(i => i.Text == "Rename");

        Assert.True(rename.IsEnabled);
    }
}
