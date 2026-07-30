using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// The item context menu's Rename command: reuses the shared <see cref="InlineEditorHost"/> the
/// new-folder flow owns, seeded with the row's current name rather than a placeholder. A failed
/// commit would otherwise surface a real, blocking <c>ThemedDialogs.Error</c> modal that a headless
/// test has no way to dismiss, so failure-path tests here route it through
/// <see cref="FileBrowserView.ErrorOverrideForTest"/> instead.
/// </summary>
[Collection("ThemeManager")]
public class FileBrowserRenameTests : IDisposable
{
    private readonly List<string> _tempDirs = [];
    private readonly List<FileBrowserView> _views = [];

    public FileBrowserRenameTests() => ThemeManager.Initialize();

    public void Dispose()
    {
        foreach (var view in _views)
            view.Dispose();
        foreach (var dir in _tempDirs)
            Directory.Delete(dir, recursive: true);
    }

    private FileBrowserView OpenArrangedViewWithOneFile(out string dir)
    {
        dir = Path.Combine(Path.GetTempPath(), "drui_fbv_rename_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        File.WriteAllText(Path.Combine(dir, "a.txt"), "x");

        var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null);
        _views.Add(view);
        view.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(view);
        view.ArrangeOverride(new Rectangle(0, 0, 900, 600));
        return view;
    }

    [Fact]
    public void BeginRename_OpensTheSharedEditor_SeededWithTheCurrentNameAndRowSelected()
    {
        var view = OpenArrangedViewWithOneFile(out _); // [0]="..", [1]=a.txt

        view.BeginRenameForTest(1);

        Assert.True(view.NewFolderHostForTest.IsOpen);
        Assert.Equal(1, view.RenameRowForTest);
        Assert.Equal("a.txt", view.RenameEditorForTest!.Text);
        Assert.Equal(1, view.ListForTest.SelectedIndex);
    }

    [Fact]
    public void BeginRename_OnTheParentRow_DoesNothing()
    {
        var view = OpenArrangedViewWithOneFile(out _);

        view.BeginRenameForTest(0); // ".."

        Assert.False(view.NewFolderHostForTest.IsOpen);
        Assert.Equal(-1, view.RenameRowForTest);
    }

    [Fact]
    public void BeginRename_WhileCreatingAFolder_DoesNothing()
    {
        var view = OpenArrangedViewWithOneFile(out _);
        view.BeginNewFolderForTest();

        view.BeginRenameForTest(2); // the placeholder shifted a.txt down by one

        Assert.Equal(-1, view.RenameRowForTest);
        Assert.True(view.NewFolderRowForTest >= 0);
    }

    [Fact]
    public void Rename_EnterClaimsTheKey_RenamesOnDiskAndReselectsTheRow()
    {
        var view = OpenArrangedViewWithOneFile(out var dir);
        view.BeginRenameForTest(1);
        view.RenameEditorForTest!.Text = "renamed.txt";

        Assert.True(view.TryClaimInlineEditorKey(VirtualKeys.Return));

        Assert.False(File.Exists(Path.Combine(dir, "a.txt")));
        Assert.True(File.Exists(Path.Combine(dir, "renamed.txt")));
        Assert.Equal(-1, view.RenameRowForTest);
        Assert.False(view.NewFolderHostForTest.IsOpen);

        int selected = view.ListForTest.SelectedIndex;
        Assert.True(selected >= 0, "the renamed row should be reselected");
        Assert.Equal("renamed.txt", view.EntriesForTest[selected].Name);
    }

    [Fact]
    public void Rename_WithAnInvalidName_StillClaimsEnter_AndKeepsTheEditorOpen()
    {
        var view = OpenArrangedViewWithOneFile(out var dir);
        view.BeginRenameForTest(1);
        view.RenameEditorForTest!.Text = "bad<>name";

        Assert.True(view.TryClaimInlineEditorKey(VirtualKeys.Return));

        Assert.True(view.NewFolderHostForTest.IsOpen);
        Assert.True(view.RenameRowForTest >= 0);
        Assert.True(File.Exists(Path.Combine(dir, "a.txt")));
    }

    [Fact]
    public void Rename_ToAnExistingName_SurfacesTheErrorAndKeepsTheEditorOpen()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_rename_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
        File.WriteAllText(Path.Combine(dir, "b.txt"), "x");
        var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null);
        _views.Add(view);
        view.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(view);
        view.ArrangeOverride(new Rectangle(0, 0, 900, 600));
        string? capturedError = null;
        view.ErrorOverrideForTest = (message, _) => capturedError = message;
        view.BeginRenameForTest(1); // [0]="..", [1]=a.txt, [2]=b.txt

        view.RenameEditorForTest!.Text = "b.txt"; // collides with the existing b.txt
        Assert.True(view.TryClaimInlineEditorKey(VirtualKeys.Return));

        Assert.NotNull(capturedError);
        Assert.True(view.NewFolderHostForTest.IsOpen); // failure keeps the editor open
        Assert.True(view.RenameRowForTest >= 0);
        Assert.True(File.Exists(Path.Combine(dir, "a.txt")));
        Assert.True(File.Exists(Path.Combine(dir, "b.txt")));
    }

    [Fact]
    public void Rename_EmptyBoxOrUnchangedName_CommitsWithoutTouchingTheFile()
    {
        var view = OpenArrangedViewWithOneFile(out var dir);
        view.BeginRenameForTest(1);
        view.RenameEditorForTest!.Text = "";

        Assert.True(view.TryClaimInlineEditorKey(VirtualKeys.Return));

        Assert.False(view.NewFolderHostForTest.IsOpen);
        Assert.True(File.Exists(Path.Combine(dir, "a.txt")));
    }

    [Fact]
    public void Rename_EscapeCancelsTheEdit_WithoutTouchingTheFile()
    {
        var view = OpenArrangedViewWithOneFile(out var dir);
        view.BeginRenameForTest(1);
        view.RenameEditorForTest!.Text = "renamed.txt";

        Assert.True(view.TryClaimInlineEditorKey(VirtualKeys.Escape));

        Assert.False(view.NewFolderHostForTest.IsOpen);
        Assert.Equal(-1, view.RenameRowForTest);
        Assert.True(File.Exists(Path.Combine(dir, "a.txt")));
        Assert.False(File.Exists(Path.Combine(dir, "renamed.txt")));
    }
}
