namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Enter and Esc typed into the file browser's own text fields. Under <see cref="WindowDialog"/> a
/// focused text box holds OS focus in its native EDIT, so the dialog never sees those keys; the fields'
/// <see cref="TextBox.Submitted"/> / <see cref="TextBox.Cancelled"/> events have to carry them.
/// </summary>
[Collection("ThemeManager")]
public sealed class FileBrowserKeyWiringTests : IDisposable
{
    private readonly List<string> _dirs = [];
    private readonly List<FileBrowserView> _views = [];

    public FileBrowserKeyWiringTests() => ThemeManager.Initialize();

    public void Dispose()
    {
        foreach (var view in _views)
            view.Dispose();
        foreach (var dir in _dirs)
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
    }

    private FileBrowserView View(FileBrowserMode mode, out string dir, string? defaultName = null)
    {
        dir = Path.Combine(Path.GetTempPath(), "drui_fbkeys_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
        _dirs.Add(dir);
        var view = new FileBrowserView(mode, null, dir, defaultName);
        _views.Add(view);
        view.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(view);
        view.ArrangeOverride(new Rectangle(0, 0, 900, 600));
        return view;
    }

    [Fact]
    public void NameBox_Enter_ConfirmsTheTypedName()
    {
        var view = View(FileBrowserMode.Save, out var dir, "out.txt");
        string? confirmed = null;
        view.Confirmed += path => confirmed = path;

        view.NameBoxForTest!.RaiseSubmittedForTest();

        Assert.Equal(Path.Combine(dir, "out.txt"), confirmed);
    }

    [Fact]
    public void NameBox_Escape_CancelsThePicker()
    {
        var view = View(FileBrowserMode.Save, out _, "out.txt");
        bool cancelled = false;
        view.Cancelled += () => cancelled = true;

        Assert.True(view.NameBoxForTest!.HandleEscapeKey());

        Assert.True(cancelled);
    }

    [Fact]
    public void SearchBox_Escape_CancelsThePicker()
    {
        var view = View(FileBrowserMode.Open, out _);
        bool cancelled = false;
        view.Cancelled += () => cancelled = true;

        Assert.True(view.SearchBoxForTest.HandleEscapeKey());

        Assert.True(cancelled);
    }

    [Fact]
    public void FolderMode_HasNoNameBox()
    {
        var view = View(FileBrowserMode.Folder, out _);

        Assert.Null(view.NameBoxForTest);
    }

    [Fact]
    public void RenameEnter_ReturnsFocusToTheList()
    {
        var view = View(FileBrowserMode.Open, out _);
        var window = new Window { Width = 900, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        window.Add(view);
        view.BeginRenameForTest(1); // [0] = "..", [1] = a.txt
        var editor = view.RenameEditorForTest!;
        editor.Text = "b.txt";

        editor.RaiseSubmittedForTest();

        Assert.Same(view.ListForTest, router.FocusedControl);
    }
}
