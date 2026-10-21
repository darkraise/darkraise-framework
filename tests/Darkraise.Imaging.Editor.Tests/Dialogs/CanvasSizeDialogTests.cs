using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

using Color = Darkraise.Win32UI.Graphics.Color;
using ColorRgba = Darkraise.Imaging.Primitives.ColorRgba;

public sealed class CanvasSizeDialogTests
{
    [Fact]
    public void EveryFieldIsLabelLeftInOneColumn()
    {
        using var window = new Window();
        _ = CanvasSizeDialog.ShowAsync(
            window,
            new CanvasSizeViewModel(800, 600),
            new FakeLayerEditPort(),
            _ => { },
            TestContext.Current.CancellationToken
        );
        var dialog = Assert.IsType<ModalDialog>(window.Children[^1]);
        var fields = Descendants((ContainerControl)dialog.Content!).OfType<Field>().ToArray();
        Assert.NotEmpty(fields);
        Assert.All(fields, f => Assert.Equal(Orientation.Horizontal, f.Orientation));
        Assert.Single(fields.Select(f => f.LabelWidth).Distinct());
    }

    [Fact]
    public void TheExtensionColourIsShownFromTheStartAndDisabledUntilTheFillIsTicked()
    {
        using var window = new Window();
        var vm = new CanvasSizeViewModel(800, 600) { ExtensionColor = new ColorRgba(0x10, 0x20, 0x30, 255) };
        _ = CanvasSizeDialog.ShowAsync(window, vm, new FakeLayerEditPort(), _ => { }, TestContext.Current.CancellationToken);
        var content = (ContainerControl)Assert.IsType<ModalDialog>(window.Children[^1]).Content!;
        var picker = Descendants(content).OfType<ColorPicker>().Single(p => p.Name == "extensionColor");

        Assert.Equal(new Color(0x10, 0x20, 0x30), picker.Value);
        Assert.True(picker.Disabled);

        Descendants(content).OfType<CheckBox>().Single(c => c.Name == "fillExtension").IsChecked = true;
        Assert.False(picker.Disabled);

        picker.Value = new Color(0x40, 0x50, 0x60);
        Assert.Equal(new ColorRgba(0x40, 0x50, 0x60, 255), vm.ExtensionColor);
    }

    private static IEnumerable<Control> Descendants(ContainerControl root)
    {
        foreach (var child in root.Children)
        {
            yield return child;
            if (child is ContainerControl container)
                foreach (var descendant in Descendants(container))
                    yield return descendant;
        }
    }
}
