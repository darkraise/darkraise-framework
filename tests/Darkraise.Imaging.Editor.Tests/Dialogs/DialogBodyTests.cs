using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

/// <summary>
/// A dialog's card is as tall as its body. A plain <see cref="ScrollViewer"/> body fills whatever height the
/// dialog offers, which left the four scrolling dialogs as tall as the window with empty body below the last row.
/// </summary>
[Collection("ThemeManager")]
public sealed class DialogBodyTests
{
    [Theory]
    [InlineData("Image Size")]
    [InlineData("Canvas Size")]
    [InlineData("Export As")]
    [InlineData("New Document")]
    public void TheBodyScrollerHugsItsContent(string name)
    {
        using var window = new Window();
        var dialog = DialogFixtures.Open(window, name);
        Assert.True(Assert.IsType<ScrollViewer>(dialog.Content).HugContent);
    }

    [Fact]
    public void ImageSizeIsAsTallAsItsRowsNotAsTheOffer()
    {
        using var window = new Window();
        var dialog = DialogFixtures.Open(window, "Image Size");

        int height = dialog.Content!.Measure(new Size(440, 1000)).Height;

        Assert.True(height < 1000, $"the body measured {height} px against a 1000 px offer");
    }
}
