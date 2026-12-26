using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// The item and empty-area context menus' shape: the six item commands the user picked (Rename,
/// Delete, Cut, Copy, Copy path, Copy name), no Open/Open-location, Rename disabled across a
/// multi-selection; the empty-area menu (New folder, Refresh, Paste), New folder/Paste disabled at the
/// drives view, Paste additionally disabled with nothing on the clipboard. Most of these are built
/// headlessly without executing any command, mirroring <see cref="ListBoxContextMenuTests"/> — the
/// Paste tests are the exception, since <see cref="FileBrowserView.PasteSourcesOverrideForTest"/>
/// makes its dispatch (success and failure) just as deterministic to exercise as the shape checks.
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
        GC.SuppressFinalize(this);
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

    private FileBrowserView OpenViewAtDrivesRoot()
    {
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        _views.Add(view);
        view.SeedForTest(null, selectedIndex: -1, typedName: ""); // "This PC" — _currentDir == null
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

    // ── Empty-area menu shape ──

    [Fact]
    public void EmptyAreaMenu_ListsNewFolderRefreshAndPaste()
    {
        var view = OpenViewWithOneFile();
        view.PasteSourcesOverrideForTest = () => [];

        var labels = view.BuildEmptyAreaContextMenuForTest()!.Items.Where(i => !i.IsSeparator).Select(i => i.Text).ToList();

        Assert.Equal(["New folder", "Refresh", "Paste"], labels);
    }

    [Fact]
    public void EmptyAreaMenu_DisablesPasteWithAnEmptyClipboard()
    {
        var view = OpenViewWithOneFile();
        // A read seam rather than the real clipboard — see PasteSourcesOverrideForTest's own doc
        // comment for why touching the real, machine-global clipboard here would be flaky.
        view.PasteSourcesOverrideForTest = () => [];

        var paste = view.BuildEmptyAreaContextMenuForTest()!.Items.First(i => i.Text == "Paste");

        Assert.False(paste.IsEnabled);
    }

    [Fact]
    public void EmptyAreaMenu_EnablesPasteWithFilesOnTheClipboard()
    {
        var view = OpenViewWithOneFile();
        view.PasteSourcesOverrideForTest = () => [@"C:\somewhere\file.txt"];

        var paste = view.BuildEmptyAreaContextMenuForTest()!.Items.First(i => i.Text == "Paste");

        Assert.True(paste.IsEnabled);
    }

    [Fact]
    public void EmptyAreaMenu_DisablesNewFolderAtTheDrivesView()
    {
        var view = OpenViewAtDrivesRoot();

        var newFolder = view.BuildEmptyAreaContextMenuForTest()!.Items.First(i => i.Text == "New folder");

        Assert.False(newFolder.IsEnabled);
    }

    [Fact]
    public void EmptyAreaMenu_DisablesPasteAtTheDrivesView()
    {
        var view = OpenViewAtDrivesRoot();
        // Non-empty on purpose: proves the drives view itself gates Paste, not an empty clipboard.
        view.PasteSourcesOverrideForTest = () => [@"C:\somewhere\file.txt"];

        var paste = view.BuildEmptyAreaContextMenuForTest()!.Items.First(i => i.Text == "Paste");

        Assert.False(paste.IsEnabled);
    }

    // ── Paste execution ──

    [Fact]
    public void Paste_MovesTheCutSource_AndClearsThePendingCut()
    {
        var view = OpenViewWithOneFile(); // [0]="..", [1]=a.txt
        var sourceDir = view.CurrentDirForTest!;
        var cutPath = Path.Combine(sourceDir, "a.txt");
        var destDir = NewTempDir();

        view.CopyToClipboardOverrideForTest = _ => true;
        view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false);
        view.BuildItemContextMenuForTest(1)!.Items.First(i => i.Text == "Cut").Command!.Execute(null);
        Assert.True(view.PendingMoveForTest); // precondition: a cut is pending

        view.SeedForTest(destDir, selectedIndex: -1, typedName: ""); // browse to where the cut file gets pasted
        view.PasteSourcesOverrideForTest = () => [cutPath]; // the clipboard's payload matches what was cut
        view.BuildEmptyAreaContextMenuForTest()!.Items.First(i => i.Text == "Paste").Command!.Execute(null);

        Assert.False(File.Exists(cutPath));
        Assert.True(File.Exists(Path.Combine(destDir, "a.txt")));
        Assert.False(view.PendingMoveForTest); // the completed paste consumed the cut
    }

    [Fact]
    public void Paste_OnFailure_ReportsTheErrorAndDoesNotConsumeThePendingCut()
    {
        var view = OpenViewWithOneFile(); // dir already has "a.txt"
        var sourceDir = view.CurrentDirForTest!;
        var cutPath = Path.Combine(sourceDir, "a.txt");
        var otherDir = NewTempDir();
        File.WriteAllText(Path.Combine(otherDir, "a.txt"), "y"); // same name -> collides with the cut file

        view.CopyToClipboardOverrideForTest = _ => true;
        view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false);
        view.BuildItemContextMenuForTest(1)!.Items.First(i => i.Text == "Cut").Command!.Execute(null);
        Assert.True(view.PendingMoveForTest); // precondition: a cut is pending

        view.SeedForTest(otherDir, selectedIndex: -1, typedName: "");
        string? capturedError = null;
        view.ErrorOverrideForTest = (message, _) => capturedError = message;
        view.PasteSourcesOverrideForTest = () => [cutPath]; // matches what was cut
        int before = view.RefreshCountForTest;

        view.BuildEmptyAreaContextMenuForTest()!.Items.First(i => i.Text == "Paste").Command!.Execute(null);

        Assert.NotNull(capturedError);
        Assert.True(view.PendingMoveForTest); // a failed paste must not consume the pending cut
        Assert.Equal(before + 1, view.RefreshCountForTest); // still refreshes despite the failure
        Assert.True(File.Exists(cutPath)); // the source was never touched
    }

    /// <summary>
    /// Regression test for a defect where <c>_pendingMove</c> was a bare flag with no record of what
    /// was actually cut: switching to another app, copying a DIFFERENT set of files there, and coming
    /// back to Paste would move those files — not the ones the user cut — because the flag alone could
    /// not tell the clipboard's payload had changed underneath it.
    /// </summary>
    [Fact]
    public void Paste_WhenTheClipboardNoLongerMatchesTheCutSelection_CopiesInsteadOfMoving()
    {
        var view = OpenViewWithOneFile(); // [0]="..", [1]=a.txt
        var sourceDir = view.CurrentDirForTest!;
        var cutPath = Path.Combine(sourceDir, "a.txt");
        var otherDir = NewTempDir();
        var otherFile = Path.Combine(otherDir, "other.txt");
        File.WriteAllText(otherFile, "y");

        view.CopyToClipboardOverrideForTest = _ => true;
        view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false);
        view.BuildItemContextMenuForTest(1)!.Items.First(i => i.Text == "Cut").Command!.Execute(null);
        Assert.True(view.PendingMoveForTest); // precondition: a cut is pending

        var destDir = NewTempDir();
        view.SeedForTest(destDir, selectedIndex: -1, typedName: "");
        // Simulates another app's Copy landing on the clipboard after our Cut — the pending-move flag
        // is still set, but the payload it was set for is gone.
        view.PasteSourcesOverrideForTest = () => [otherFile];

        view.BuildEmptyAreaContextMenuForTest()!.Items.First(i => i.Text == "Paste").Command!.Execute(null);

        Assert.True(File.Exists(otherFile)); // copied, not moved — the unrelated source must survive
        Assert.True(File.Exists(Path.Combine(destDir, "other.txt")));
        Assert.True(File.Exists(cutPath)); // the file actually cut was never touched by this paste
    }
}
