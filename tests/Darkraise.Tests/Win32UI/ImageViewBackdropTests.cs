namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ImageViewBackdropTests
{
    public ImageViewBackdropTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(ImageBackdrop.Black, 0, 0, 0)]
    [InlineData(ImageBackdrop.White, 255, 255, 255)]
    [InlineData(ImageBackdrop.Red, 255, 0, 0)]
    [InlineData(ImageBackdrop.Green, 0, 255, 0)]
    [InlineData(ImageBackdrop.Blue, 0, 0, 255)]
    [InlineData(ImageBackdrop.Custom, 42, 110, 187)]
    public void SolidBackdrop_FillsViewportBeforeTransparentImage(ImageBackdrop backdrop, byte r, byte g, byte b)
    {
        using var view = new ImageView
        {
            Width = 64,
            Height = 48,
            Backdrop = backdrop,
            BackdropColor = new Color(42, 110, 187),
        };
        byte[] pixels = [0, 0, 0, 0, 0, 0, 128, 128];
        byte[] original = [.. pixels];
        view.SetImage(pixels, 2, 1);
        var context = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, context, view.Width, view.Height);
        var fill = Assert.Single(context.Rects.Where(rect => rect.Op == "FillRectangle"));
        Assert.Equal(new Color(r, g, b), fill.Color);
        Assert.Equal(64f, fill.W);
        Assert.Equal(48f, fill.H);
        Assert.True(fill.Sequence < Assert.Single(context.Images).Sequence);
        Assert.Equal(original, pixels);
    }

    [Fact]
    public void CheckerboardAndSuppressedBackdrop_PreserveExistingBehavior()
    {
        using var view = new ImageView { Width = 64, Height = 48 };
        Assert.Equal(ImageBackdrop.Checkerboard, view.Backdrop);
        view.SetImage(new byte[4], 1, 1);
        var context = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, context, view.Width, view.Height);
        Assert.True(context.Rects.Count(rect => rect.Op == "FillRectangle") > 1);
        view.Backdrop = ImageBackdrop.Red;
        view.ShowCheckerboard = false;
        context = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, context, view.Width, view.Height);
        Assert.Empty(context.Rects.Where(rect => rect.Op == "FillRectangle"));
        Assert.Single(context.Images);
    }
}
