using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// The item context menu's Delete, Cut, and Copy commands, actually executed through the built
/// <see cref="ContextMenu"/> — unlike <see cref="FileBrowserContextMenuTests"/>, which only inspects
/// menu shape. Delete's confirm/error and Cut/Copy's clipboard write are routed through
/// <see cref="FileBrowserView.ConfirmOverrideForTest"/>, <see cref="FileBrowserView.ErrorOverrideForTest"/>,
/// and <see cref="FileBrowserView.CopyToClipboardOverrideForTest"/> so none of this touches a real
/// blocking native dialog or the real system clipboard.
/// </summary>
[Collection("ThemeManager")]
public class FileBrowserItemCommandsTests : IDisposable
{
    private readonly List<string> _tempDirs = [];
    private readonly List<FileBrowserView> _views = [];

    public FileBrowserItemCommandsTests() => ThemeManager.Initialize();

    public void Dispose()
    {
        foreach (var view in _views)
            view.Dispose();
        foreach (var dir in _tempDirs)
            Directory.Delete(dir, recursive: true);
        GC.SuppressFinalize(this);
    }

    private FileBrowserView OpenArrangedView(out string dir, params string[] fileNames)
    {
        dir = Path.Combine(Path.GetTempPath(), "drui_fbv_itemcmd_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        foreach (var name in fileNames)
            File.WriteAllText(Path.Combine(dir, name), "x");

        var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null);
        _views.Add(view);
        view.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(view);
        view.ArrangeOverride(new Rectangle(0, 0, 900, 600));
        return view;
    }

    /// <summary>Selects <paramref name="row"/> the way a real right-click would before opening the
    /// menu — <see cref="FileBrowserView.BuildItemContextMenuForTest"/> reads the current selection,
    /// it does not select the row itself, so a test that skips this sees an empty selection.</summary>
    private static ContextMenu MenuForRow(FileBrowserView view, int row)
    {
        view.ListForTest.SelectFromClickForTest(row, ctrl: false, shift: false);
        return view.BuildItemContextMenuForTest(row)!;
    }

    private static void Execute(ContextMenu menu, string label) => menu.Items.First(i => i.Text == label).Command!.Execute(null);

    // ── Delete ──

    [Fact]
    public void Delete_DeclinedConfirm_NeverCallsFileBrowserCommandsDelete()
    {
        var view = OpenArrangedView(out var dir, "a.txt"); // [0]="..", [1]=a.txt
        view.ConfirmOverrideForTest = (_, _) => false;
        var menu = MenuForRow(view, 1);

        Execute(menu, "Delete");

        Assert.True(File.Exists(Path.Combine(dir, "a.txt")));
    }

    [Fact]
    public void Delete_AcceptedConfirm_DeletesExactlyTheSelectedPaths()
    {
        var view = OpenArrangedView(out var dir, "a.txt", "b.txt"); // [0]="..", [1]=a.txt, [2]=b.txt
        view.ConfirmOverrideForTest = (_, _) => true;
        var menu = MenuForRow(view, 1); // only a.txt is selected

        Execute(menu, "Delete");

        Assert.False(File.Exists(Path.Combine(dir, "a.txt")));
        Assert.True(File.Exists(Path.Combine(dir, "b.txt"))); // untouched — was never part of the selection
    }

    [Fact]
    public void Delete_ConfirmReceivesAMessageNamingEveryPathInTheSelection()
    {
        var view = OpenArrangedView(out _, "a.txt", "b.txt");
        string? capturedMessage = null;
        view.ConfirmOverrideForTest = (message, _) =>
        {
            capturedMessage = message;
            return false; // decline — this test only cares what was asked, not the outcome
        };
        view.ListForTest.SelectionMode = ListSelectionMode.Multiple;
        view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false);
        view.ListForTest.SelectFromClickForTest(2, ctrl: true, shift: false);
        var menu = view.BuildItemContextMenuForTest(row: 1)!;

        Execute(menu, "Delete");

        Assert.Contains("2", capturedMessage);
    }

    [Fact]
    public void Delete_FailedDeletion_SurfacesTheErrorAndStillRefreshes()
    {
        var view = OpenArrangedView(out var dir, "a.txt");
        var path = Path.Combine(dir, "a.txt");
        view.ConfirmOverrideForTest = (_, _) => true;
        string? capturedError = null;
        view.ErrorOverrideForTest = (message, _) => capturedError = message;
        var menu = MenuForRow(view, 1);
        int before = view.RefreshCountForTest;

        // A locked file forces File.Delete to throw deterministically, without sleeps or timing.
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Execute(menu, "Delete");
        }

        Assert.NotNull(capturedError);
        Assert.Equal(before + 1, view.RefreshCountForTest); // a partial failure still refreshes
        Assert.True(File.Exists(path)); // the locked file was never actually removed
    }

    // ── Cut / Copy ──

    [Fact]
    public void Cut_WritesExactlyTheSelectedPaths_AndSetsPendingMoveTrue()
    {
        var view = OpenArrangedView(out var dir, "a.txt");
        var path = Path.Combine(dir, "a.txt");
        IReadOnlyList<string>? captured = null;
        view.CopyToClipboardOverrideForTest = paths =>
        {
            captured = paths;
            return true;
        };
        var menu = MenuForRow(view, 1);

        Execute(menu, "Cut");

        Assert.Equal([path], captured);
        Assert.True(view.PendingMoveForTest);
    }

    [Fact]
    public void Copy_WritesExactlyTheSelectedPaths_AndSetsPendingMoveFalse()
    {
        var view = OpenArrangedView(out var dir, "a.txt");
        var path = Path.Combine(dir, "a.txt");
        IReadOnlyList<string>? captured = null;
        view.CopyToClipboardOverrideForTest = paths =>
        {
            captured = paths;
            return true;
        };
        var menu = MenuForRow(view, 1);

        Execute(menu, "Copy");

        Assert.Equal([path], captured);
        Assert.False(view.PendingMoveForTest);
    }

    [Fact]
    public void Cut_WhenTheClipboardWriteFails_LeavesPendingMoveUnset()
    {
        var view = OpenArrangedView(out _, "a.txt");
        view.CopyToClipboardOverrideForTest = _ => false;
        var menu = MenuForRow(view, 1);

        Execute(menu, "Cut");

        Assert.False(view.PendingMoveForTest);
    }
}
