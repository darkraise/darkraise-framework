namespace Darkraise.Tests.Win32UI;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Dialogs;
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
}
