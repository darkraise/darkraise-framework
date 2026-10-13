using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation;

public class ImageFinderTests
{
    [Fact]
    public void FindInPixels_ExactMatch()
    {
        var screenshot = new ImageData(
            [
                0xFF000000,
                0xFF000000,
                0xFF000000,
                0xFF000000,
                0xFF000000,
                0xFFFF0000,
                0xFF00FF00,
                0xFF000000,
                0xFF000000,
                0xFF0000FF,
                0xFFFFFF00,
                0xFF000000,
                0xFF000000,
                0xFF000000,
                0xFF000000,
                0xFF000000,
            ],
            4,
            4
        );

        var template = new ImageData([0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0xFFFFFF00], 2, 2);

        var result = ImageFinder.FindInPixels(screenshot, template, 0);
        Assert.NotNull(result);
        Assert.Equal(new AutoPoint(1, 1), result.Value);
    }

    [Fact]
    public void FindInPixels_NotFound()
    {
        var screenshot = new ImageData([0xFF000000, 0xFF000000, 0xFF000000, 0xFF000000], 2, 2);

        var template = new ImageData([0xFFFF0000], 1, 1);

        var result = ImageFinder.FindInPixels(screenshot, template, 0);
        Assert.Null(result);
    }

    [Fact]
    public void FindInPixels_WithTolerance()
    {
        var screenshot = new ImageData(
            [
                0xFF800000, // R=0x80
            ],
            1,
            1
        );

        var template = new ImageData(
            [
                0xFF850000, // R=0x85 (diff = 5)
            ],
            1,
            1
        );

        // No tolerance — should not match
        Assert.Null(ImageFinder.FindInPixels(screenshot, template, 0));

        // Tolerance of 5 — should match
        Assert.NotNull(ImageFinder.FindInPixels(screenshot, template, 5));

        // Tolerance of 4 — should not match
        Assert.Null(ImageFinder.FindInPixels(screenshot, template, 4));
    }

    [Fact]
    public void FindInPixels_TemplateLargerThanScreenshot()
    {
        var screenshot = new ImageData([0xFFFF0000], 1, 1);
        var template = new ImageData([0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0xFFFFFFFF], 2, 2);

        Assert.Null(ImageFinder.FindInPixels(screenshot, template, 0));
    }

    [Fact]
    public void FindInPixels_TopLeftCorner()
    {
        var screenshot = new ImageData(
            [0xFFFF0000, 0xFF00FF00, 0xFF000000, 0xFF0000FF, 0xFFFFFF00, 0xFF000000, 0xFF000000, 0xFF000000, 0xFF000000],
            3,
            3
        );

        var template = new ImageData([0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0xFFFFFF00], 2, 2);

        var result = ImageFinder.FindInPixels(screenshot, template, 0);
        Assert.NotNull(result);
        Assert.Equal(new AutoPoint(0, 0), result.Value);
    }

    [Fact]
    public void FindInPixels_BottomRightCorner()
    {
        var screenshot = new ImageData(
            [0xFF000000, 0xFF000000, 0xFF000000, 0xFF000000, 0xFFFF0000, 0xFF00FF00, 0xFF000000, 0xFF0000FF, 0xFFFFFF00],
            3,
            3
        );

        var template = new ImageData([0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0xFFFFFF00], 2, 2);

        var result = ImageFinder.FindInPixels(screenshot, template, 0);
        Assert.NotNull(result);
        Assert.Equal(new AutoPoint(1, 1), result.Value);
    }

    [Fact]
    public void FindInPixels_TransparentTemplatePixels()
    {
        var screenshot = new ImageData([0xFFFF0000, 0xFF123456, 0xFF0000FF, 0xFF654321], 2, 2);

        // Template with transparent pixel at (1,0)
        var template = new ImageData(
            [
                0xFFFF0000,
                0x00000000, // transparent pixel should be skipped
                0xFF0000FF,
                0xFF654321,
            ],
            2,
            2
        );

        var result = ImageFinder.FindInPixels(screenshot, template, 0);
        Assert.NotNull(result);
        Assert.Equal(new AutoPoint(0, 0), result.Value);
    }

    [Fact]
    public void WaitDisappear_InWindow_TemplateThatCannotFit_ReturnsTrue()
    {
        var subRect = AutoRect.FromXYWH(0, 0, 16, 16);
        var template = new ImageData(new uint[32 * 32], 32, 32);

        Assert.True(ImageFinder.WaitDisappear(1, WindowHandle.Desktop, template, subRect: subRect));
    }
}
