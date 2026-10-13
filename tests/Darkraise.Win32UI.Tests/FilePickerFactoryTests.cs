namespace Darkraise.Win32UI.Tests;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public sealed class FilePickerFactoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "drui_picker_" + Guid.NewGuid().ToString("N"));

    public FilePickerFactoryTests()
    {
        ThemeManager.Initialize();
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Theory]
    [InlineData((int)FileBrowserMode.Open, 1040, 660)]
    [InlineData((int)FileBrowserMode.Save, 1040, 660)]
    [InlineData((int)FileBrowserMode.Folder, 680, 540)]
    public void Create_ConfiguresTheWindowHostForEachMode(int mode, int width, int height)
    {
        var picker = FilePickerFactory.Create((FileBrowserMode)mode, "Pick", null, _dir, null, multiSelect: false);

        Assert.Equal("Pick", picker.Dialog.Title);
        Assert.Same(picker.View, picker.Dialog.Content);
        Assert.Equal(width, picker.View.Width);
        Assert.Equal(height, picker.View.Height);
        Assert.Null(picker.Dialog.Buttons);
        Assert.Equal(DialogSize.Auto, picker.Dialog.Size);
        Assert.True(picker.Dialog.Resizable);
        Assert.Equal(0, picker.Dialog.ContentPadding.Horizontal + picker.Dialog.ContentPadding.Vertical);
        Assert.False(picker.Dialog.ShowFooterDivider);
    }

    [Fact]
    public void Confirming_StoresThePathAndClosesWithOk()
    {
        var picker = FilePickerFactory.Create(FileBrowserMode.Save, "Save", null, _dir, "out.txt", multiSelect: false);
        DialogResult? closedWith = null;
        picker.Dialog.Closed += r => closedWith = r;

        picker.View.TriggerConfirm();

        Assert.Equal(DialogResult.OK, closedWith);
        Assert.Equal(Path.Combine(_dir, "out.txt"), picker.Path);
        Assert.Equal(new[] { Path.Combine(_dir, "out.txt") }, picker.Paths);
    }

    [Fact]
    public void ATitleBarClose_LeavesNoPaths()
    {
        var picker = FilePickerFactory.Create(FileBrowserMode.Open, "Open", null, _dir, null, multiSelect: true);
        DialogResult? closedWith = null;
        picker.Dialog.Closed += r => closedWith = r;

        picker.Dialog.RequestClose();

        Assert.Equal(DialogResult.Cancel, closedWith);
        Assert.Null(picker.Paths);
        Assert.Null(picker.Path);
    }

    // modals.md: "in the file pickers, Enter confirms from the list and the file-name box, not from
    // anywhere in the window". The picker nominates no default button, and these pin that.
    private (FilePicker Picker, InputRouter Router) KeyedPicker(FileBrowserMode mode)
    {
        Directory.CreateDirectory(Path.Combine(_dir, "sub"));
        File.WriteAllText(Path.Combine(_dir, "a.txt"), "x");
        var picker = FilePickerFactory.Create(mode, "Pick", null, _dir, null, multiSelect: false);
        picker.View.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(picker.View);
        picker.View.ArrangeOverride(new Rectangle(0, 0, 900, 600));
        var router = new InputRouter(picker.Dialog);
        picker.Dialog.SetInputRouterForTest(router);
        return (picker, router);
    }

    private static void FocusRow(FilePicker picker, InputRouter router, string name)
    {
        int row = picker.View.EntriesForTest.ToList().FindIndex(e => e.Name == name);
        Assert.True(row >= 0, $"no row named {name}");
        picker.View.ListForTest.SelectFromClickForTest(row, ctrl: false, shift: false);
        router.SetFocus(picker.View.ListForTest);
    }

    [Fact]
    public void Enter_OnAFolderRow_NavigatesAndLeavesThePickerOpen()
    {
        var (picker, router) = KeyedPicker(FileBrowserMode.Open);
        FocusRow(picker, router, "sub");

        Assert.True(router.HandleKeyDown(0x0D));

        Assert.Equal(Path.Combine(_dir, "sub"), picker.View.CurrentDirForTest);
        Assert.Equal(DialogResult.None, picker.Dialog.Result);
    }

    [Fact]
    public void Enter_OnAFileRow_ConfirmsItInOpenMode()
    {
        var (picker, router) = KeyedPicker(FileBrowserMode.Open);
        FocusRow(picker, router, "a.txt");

        Assert.True(router.HandleKeyDown(0x0D));

        Assert.Equal(DialogResult.OK, picker.Dialog.Result);
        Assert.Equal(Path.Combine(_dir, "a.txt"), picker.Path);
    }

    [Fact]
    public void Enter_OnAFileRow_FillsTheNameBoxInSaveMode()
    {
        var (picker, router) = KeyedPicker(FileBrowserMode.Save);
        FocusRow(picker, router, "a.txt");

        Assert.True(router.HandleKeyDown(0x0D));

        Assert.Equal("a.txt", picker.View.NameBoxForTest!.Text);
        Assert.Equal(DialogResult.None, picker.Dialog.Result);
    }

    [Fact]
    public void Enter_WithNothingFocused_DoesNotConfirm()
    {
        var (picker, router) = KeyedPicker(FileBrowserMode.Open);

        Assert.False(router.HandleKeyDown(0x0D));

        Assert.Equal(DialogResult.None, picker.Dialog.Result);
    }

    [Fact]
    public void Escape_WithTheListFocused_CancelsThePicker()
    {
        var (picker, router) = KeyedPicker(FileBrowserMode.Open);
        FocusRow(picker, router, "a.txt");

        Assert.True(router.HandleKeyDown(0x1B));

        Assert.Equal(DialogResult.Cancel, picker.Dialog.Result);
        Assert.Null(picker.Paths);
    }
}
