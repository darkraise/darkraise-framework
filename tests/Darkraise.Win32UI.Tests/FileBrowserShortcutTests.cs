using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// The file browser's keyboard shortcuts: the context menu's verbs, plus Backspace and Ctrl+F. Ctrl
/// is passed as an argument so no test reads the live key-state table, and the confirm, clipboard and
/// paste seams keep every test away from a native dialog and the real clipboard.
/// </summary>
[Collection("ThemeManager")]
public sealed class FileBrowserShortcutTests : IDisposable
{
    private const int VkF2 = 0x71;
    private const int VkBack = 0x08;
    private const int VkDelete = 0x2E;
    private const int VkC = 0x43;
    private const int VkF = 0x46;
    private const int VkV = 0x56;
    private const int VkX = 0x58;

    private readonly List<string> _tempDirs = [];
    private readonly List<FileBrowserView> _views = [];

    public FileBrowserShortcutTests() => ThemeManager.Initialize();

    public void Dispose()
    {
        foreach (var view in _views)
            view.Dispose();
        foreach (var dir in _tempDirs)
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
    }

    private string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fbkeys_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    /// <summary>A view over a fresh directory holding <paramref name="fileNames"/>, with the list
    /// focused: row 0 is "..", the files follow in name order.</summary>
    private FileBrowserView ListFocusedView(out string dir, params string[] fileNames)
    {
        dir = TempDir();
        foreach (var name in fileNames)
            File.WriteAllText(Path.Combine(dir, name), "x");

        var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null, multiSelect: true);
        _views.Add(view);
        view.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(view);
        view.ArrangeOverride(new Rectangle(0, 0, 900, 600));
        view.ListForTest.IsFocused = true;
        return view;
    }

    private static void Select(FileBrowserView view, params int[] rows)
    {
        for (int i = 0; i < rows.Length; i++)
            view.ListForTest.SelectFromClickForTest(rows[i], ctrl: i > 0, shift: false);
    }

    [Fact]
    public void F4_OpensTheAddressEditor_AndEscapePreservesLocation()
    {
        var view = ListFocusedView(out var dir);
        Assert.False(view.HandleShortcut(0x73, ctrl: true));
        Assert.True(view.HandleShortcut(0x73, ctrl: false));
        Assert.True(view.IsEditingPathForTest);
        Assert.Equal(dir, view.PathEditorForTest!.Text);
        view.PathEditorForTest.Text = "invalid path";
        view.PathEditorForTest.HandleEscapeKey();
        Assert.False(view.IsEditingPathForTest);
        Assert.Equal(dir, view.CurrentDirForTest);
    }

    [Fact]
    public void F2_OnASingleSelectedRow_OpensTheRenameEditor()
    {
        var view = ListFocusedView(out _, "a.txt");
        Select(view, 1);

        bool consumed = view.HandleShortcut(VkF2, ctrl: false);

        Assert.True(consumed);
        Assert.Equal("a.txt", view.RenameEditorForTest?.Text);
    }

    [Fact]
    public void F2_WithSeveralRowsSelected_DoesNothing()
    {
        var view = ListFocusedView(out _, "a.txt", "b.txt");
        Select(view, 1, 2);

        bool consumed = view.HandleShortcut(VkF2, ctrl: false);

        Assert.False(consumed);
        Assert.Null(view.RenameEditorForTest);
    }

    [Fact]
    public void F2_OnTheParentRow_DoesNothing()
    {
        var view = ListFocusedView(out _, "a.txt");
        Select(view, 0);

        bool consumed = view.HandleShortcut(VkF2, ctrl: false);

        Assert.False(consumed);
        Assert.Null(view.RenameEditorForTest);
    }

    [Fact]
    public void RowVerbs_AreIgnored_WhenTheListIsNotFocused()
    {
        var view = ListFocusedView(out var dir, "a.txt");
        Select(view, 1);
        view.ListForTest.IsFocused = false;
        view.ConfirmOverrideForTest = (_, _) => true;
        var copied = new List<string>();
        view.CopyToClipboardOverrideForTest = paths =>
        {
            copied.AddRange(paths);
            return true;
        };

        Assert.False(view.HandleShortcut(VkF2, ctrl: false));
        Assert.False(view.HandleShortcut(VkDelete, ctrl: false));
        Assert.False(view.HandleShortcut(VkC, ctrl: true));
        Assert.False(view.HandleShortcut(VkX, ctrl: true));

        Assert.Null(view.RenameEditorForTest);
        Assert.True(File.Exists(Path.Combine(dir, "a.txt")));
        Assert.Empty(copied);
    }

    [Fact]
    public void Delete_AsksThenDeletesTheSelection()
    {
        var view = ListFocusedView(out var dir, "a.txt", "b.txt");
        Select(view, 1, 2);
        string? asked = null;
        view.ConfirmOverrideForTest = (message, _) =>
        {
            asked = message;
            return true;
        };

        bool consumed = view.HandleShortcut(VkDelete, ctrl: false);

        Assert.True(consumed);
        Assert.Equal("Delete these 2 items?", asked);
        Assert.False(File.Exists(Path.Combine(dir, "a.txt")));
        Assert.False(File.Exists(Path.Combine(dir, "b.txt")));
    }

    [Fact]
    public void Delete_WithNothingOperableSelected_DoesNothing()
    {
        var view = ListFocusedView(out _, "a.txt");
        Select(view, 0);
        bool asked = false;
        view.ConfirmOverrideForTest = (_, _) => asked = true;

        bool consumed = view.HandleShortcut(VkDelete, ctrl: false);

        Assert.False(consumed);
        Assert.False(asked);
    }

    [Fact]
    public void CtrlC_CopiesTheSelection_AndCtrlX_MarksItForAMove()
    {
        var view = ListFocusedView(out var dir, "a.txt");
        Select(view, 1);
        var written = new List<string>();
        view.CopyToClipboardOverrideForTest = paths =>
        {
            written.AddRange(paths);
            return true;
        };

        Assert.True(view.HandleShortcut(VkC, ctrl: true));
        Assert.Equal([Path.Combine(dir, "a.txt")], written);
        Assert.False(view.PendingMoveForTest);

        Assert.True(view.HandleShortcut(VkX, ctrl: true));
        Assert.True(view.PendingMoveForTest);
    }

    [Fact]
    public void PlainLetters_AreNotShortcuts()
    {
        var view = ListFocusedView(out _, "a.txt");
        Select(view, 1);
        bool wrote = false;
        view.CopyToClipboardOverrideForTest = _ => wrote = true;

        Assert.False(view.HandleShortcut(VkC, ctrl: false));
        Assert.False(view.HandleShortcut(VkX, ctrl: false));
        Assert.False(view.HandleShortcut(VkV, ctrl: false));
        Assert.False(view.HandleShortcut(VkF, ctrl: false));

        Assert.False(wrote);
    }

    [Fact]
    public void CtrlV_PastesTheClipboardFilesIntoTheCurrentDirectory()
    {
        var view = ListFocusedView(out var dir, "a.txt");
        var source = Path.Combine(TempDir(), "pasted.txt");
        File.WriteAllText(source, "x");
        view.PasteSourcesOverrideForTest = () => [source];

        bool consumed = view.HandleShortcut(VkV, ctrl: true);

        Assert.True(consumed);
        Assert.True(File.Exists(Path.Combine(dir, "pasted.txt")));
        Assert.True(File.Exists(source)); // a copy, since nothing was cut
    }

    [Fact]
    public void CtrlV_WithNoFilesOnTheClipboard_DoesNothing()
    {
        var view = ListFocusedView(out _, "a.txt");
        view.PasteSourcesOverrideForTest = () => [];

        Assert.False(view.HandleShortcut(VkV, ctrl: true));
    }

    [Fact]
    public void Backspace_GoesUpOneLevel_FromAnyFocus()
    {
        var view = ListFocusedView(out var dir, "a.txt");
        view.ListForTest.IsFocused = false;

        bool consumed = view.HandleShortcut(VkBack, ctrl: false);

        Assert.True(consumed);
        Assert.Equal(Path.GetDirectoryName(dir), view.CurrentDirForTest);
    }

    [Fact]
    public void Backspace_AtTheDrivesView_IsNotConsumed()
    {
        var view = ListFocusedView(out _, "a.txt");
        view.SeedForTest(null, -1, "");

        Assert.False(view.HandleShortcut(VkBack, ctrl: false));
    }

    [Fact]
    public void CtrlF_FocusesTheSearchBox()
    {
        var view = ListFocusedView(out _, "a.txt");
        var window = new Window { Width = 900, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        window.Add(view);

        bool consumed = view.HandleShortcut(VkF, ctrl: true);

        Assert.True(consumed);
        Assert.Same(view.SearchBoxForTest, router.FocusedControl);
    }

    [Fact]
    public void Shortcuts_AreIgnored_WhileARenameIsOpen()
    {
        var view = ListFocusedView(out var dir, "a.txt");
        Select(view, 1);
        view.BeginRenameForTest(1);
        view.ConfirmOverrideForTest = (_, _) => true;

        Assert.False(view.HandleShortcut(VkDelete, ctrl: false));
        Assert.False(view.HandleShortcut(VkBack, ctrl: false));

        Assert.True(File.Exists(Path.Combine(dir, "a.txt")));
        Assert.Equal(dir, view.CurrentDirForTest);
    }

    [Fact]
    public void TheList_HasTypeAhead_SoTypingJumpsByPrefix()
    {
        var view = ListFocusedView(out _, "alpha.txt", "beta.txt");

        view.ListForTest.OnChar('b');

        Assert.Equal(2, view.ListForTest.SelectedIndex);
    }

    [Fact]
    public void OnKeyDown_RoutesAnUnmodifiedKeyThroughTheShortcuts()
    {
        var view = ListFocusedView(out _, "a.txt");
        Select(view, 1);

        bool consumed = view.OnKeyDown(VkF2);

        Assert.True(consumed);
        Assert.NotNull(view.RenameEditorForTest);
    }
}
