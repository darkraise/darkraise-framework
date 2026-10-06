using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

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
