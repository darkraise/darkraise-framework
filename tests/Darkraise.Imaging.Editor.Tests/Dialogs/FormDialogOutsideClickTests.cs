using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

using Color = Darkraise.Win32UI.Graphics.Color;

[Collection("ThemeManager")]
public sealed class FormDialogOutsideClickTests
{
    public static TheoryData<string> Forms => DialogFixtures.All;

    [Theory]
    [MemberData(nameof(Forms))]
    public void AFormDialog_RefusesAnOutsideClick(string name)
    {
        using var window = new Window();

        var dialog = DialogFixtures.Open(window, name);

        Assert.False(dialog.ScrimCloses!());
    }

    [Fact]
    public void ModifySelection_RefusesAnOutsideClick()
    {
        using var window = new Window();

        _ = ModifySelectionDialog.AskAsync(window, ModifySelectionDialog.FieldFor(CommandId.ExpandSelection));
        var dialog = Assert.IsAssignableFrom<ModalDialog>(window.Children[^1]);

        Assert.False(dialog.ScrimCloses!());
    }

    [Fact]
    public void SurroundColor_RefusesAnOutsideClick()
    {
        using var window = new Window();

        _ = CanvasSurroundMenu.PickCustomAsync(window, new Color(0x80, 0x80, 0x80));
        var dialog = Assert.IsAssignableFrom<ModalDialog>(window.Children[^1]);

        Assert.False(dialog.ScrimCloses!());
    }
}
