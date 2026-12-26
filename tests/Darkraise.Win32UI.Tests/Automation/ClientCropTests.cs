using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Tests.Automation;

/// <summary>The rectangles are those Windows 11 gave for windows on a display scaled to 150 %.</summary>
public sealed class ClientCropTests
{
    static readonly WindowBounds Framed = new(
        Frame: AutoRect.FromXYWH(209, 150, 404, 347),
        Client: AutoRect.FromXYWH(211, 195, 400, 300),
        Border: (9, 0, 0)
    );

    [Fact]
    public void AFramedWindow_LosesItsTitleBarAndBorders()
    {
        var crop = ClientCrop.Of(404, 347, Framed, isChild: false, part: null);

        Assert.Equal(new ClientCrop(AutoRect.FromXYWH(2, 45, 400, 300), 0, 0, 400, 300), crop);
    }

    [Fact]
    public void ABorderlessWindow_IsTheWholePicture()
    {
        var all = AutoRect.FromXYWH(-1920, 40, 400, 300);

        var crop = ClientCrop.Of(400, 300, new WindowBounds(all, all, Border: default), isChild: false, part: null);

        Assert.Equal(new ClientCrop(AutoRect.FromXYWH(0, 0, 400, 300), 0, 0, 400, 300), crop);
    }

    [Fact]
    public void AMaximizedWindow_IsMeasuredFromWhatShows()
    {
        var bounds = new WindowBounds(new AutoRect(0, 0, 3840, 2088), new AutoRect(0, 34, 3840, 2088), Border: (11, 11, 0));

        var crop = ClientCrop.Of(3840, 2088, bounds, isChild: false, part: null);

        Assert.Equal(new ClientCrop(new AutoRect(0, 34, 3840, 2088), 0, 0, 3840, 2054), crop);
    }

    [Fact]
    public void APictureAsLargeAsTheWindowWithItsInvisibleBorders_IsMeasuredFromWhatShows()
    {
        // From before a resize by just the 18 and 9 pixels of these borders, which no captured picture has in it.
        var crop = ClientCrop.Of(422, 356, Framed, isChild: false, part: null);

        Assert.Equal(new ClientCrop(AutoRect.FromXYWH(2, 45, 418, 309), 0, 0, 418, 309), crop);
    }

    [Fact]
    public void APictureFromBeforeOrAfterAResize_HasTheClientAreaOfItsOwnSize()
    {
        var smaller = ClientCrop.Of(404, 346, Framed, isChild: false, part: null);
        var larger = ClientCrop.Of(604, 467, Framed, isChild: false, part: null);
        var part = ClientCrop.Of(604, 467, Framed, isChild: false, new AutoRect(390, 290, 410, 310));

        Assert.Equal(new ClientCrop(AutoRect.FromXYWH(2, 45, 400, 299), 0, 0, 400, 299), smaller);
        Assert.Equal(new ClientCrop(AutoRect.FromXYWH(2, 45, 600, 420), 0, 0, 600, 420), larger);
        Assert.Equal(new ClientCrop(AutoRect.FromXYWH(392, 335, 20, 20), 0, 0, 20, 20), part);
    }

    [Fact]
    public void AClientAreaThatHadNoSizeInThePicture_IsAnEmptyPicture()
    {
        var crop = ClientCrop.Of(160, 30, Framed, isChild: false, part: null);

        Assert.False(crop.HasPixels);
        Assert.Equal((156, 0), (crop.Width, crop.Height));
    }

    [Theory]
    [InlineData(304, 247)]
    [InlineData(404, 347)]
    [InlineData(422, 356)]
    [InlineData(604, 467)]
    public void AChildWindow_IsTakenWhereItLies_WhateverSizeThePictureHas(int width, int height)
    {
        var child = Framed with { Client = AutoRect.FromXYWH(221, 215, 40, 30) };

        var whole = ClientCrop.Of(width, height, child, isChild: true, part: null);
        var part = ClientCrop.Of(width, height, child, isChild: true, new AutoRect(5, 10, 35, 30));

        Assert.Equal(new ClientCrop(AutoRect.FromXYWH(12, 65, 40, 30), 0, 0, 40, 30), whole);
        Assert.Equal(new ClientCrop(AutoRect.FromXYWH(17, 75, 30, 20), 0, 0, 30, 20), part);
    }

    [Fact]
    public void AChildWindowThatThePictureDoesNotReach_KeepsItsSize()
    {
        var child = Framed with { Client = AutoRect.FromXYWH(471, 215, 100, 30) };

        var partly = ClientCrop.Of(304, 247, child, isChild: true, part: null);
        var notAtAll = ClientCrop.Of(204, 247, child, isChild: true, part: null);

        Assert.Equal(new ClientCrop(AutoRect.FromXYWH(262, 65, 42, 30), 0, 0, 100, 30), partly);
        Assert.False(notAtAll.HasPixels);
        Assert.Equal((100, 30), (notAtAll.Width, notAtAll.Height));
    }

    [Fact]
    public void APart_IsMeasuredFromTheClientAreasCorner()
    {
        var crop = ClientCrop.Of(404, 347, Framed, isChild: false, new AutoRect(10, 20, 110, 70));

        Assert.Equal(new ClientCrop(new AutoRect(12, 65, 112, 115), 0, 0, 100, 50), crop);
    }

    [Fact]
    public void APartThatLeavesTheClientArea_KeepsItsSize_AndTakesOnlyWhatIsInside()
    {
        // Above and left of the client area lies the title bar, which is in the picture but was not asked for.
        var topLeft = ClientCrop.Of(404, 347, Framed, isChild: false, new AutoRect(-10, -20, 90, 80));
        var bottomRight = ClientCrop.Of(404, 347, Framed, isChild: false, new AutoRect(350, 280, 450, 320));

        Assert.Equal(new ClientCrop(new AutoRect(2, 45, 92, 125), 10, 20, 100, 100), topLeft);
        Assert.Equal(new ClientCrop(new AutoRect(352, 325, 402, 345), 0, 0, 100, 40), bottomRight);
    }

    [Fact]
    public void APartOutsideTheClientArea_TakesNothing_AndKeepsItsSize()
    {
        var crop = ClientCrop.Of(404, 347, Framed, isChild: false, new AutoRect(500, 10, 520, 30));

        Assert.False(crop.HasPixels);
        Assert.Equal((20, 20), (crop.Width, crop.Height));
    }

    [Fact]
    public void AClientAreaWiderThanWhatShows_KeepsItsSize()
    {
        // A maximized window that draws its own title bar: its client area takes in the borders beyond the screen.
        var bounds = new WindowBounds(new AutoRect(0, 0, 3840, 2088), new AutoRect(-11, -11, 3851, 2099), Border: (11, 11, 0));

        var crop = ClientCrop.Of(3840, 2088, bounds, isChild: false, part: null);

        Assert.Equal(new ClientCrop(new AutoRect(0, 0, 3840, 2088), 11, 11, 3862, 2110), crop);
    }

    [Fact]
    public void AnEmptyClientArea_IsAnEmptyPicture()
    {
        var crop = ClientCrop.Of(
            404,
            347,
            Framed with
            {
                Client = AutoRect.FromXYWH(211, 195, 0, 0),
            },
            isChild: false,
            part: null
        );

        Assert.False(crop.HasPixels);
        Assert.Equal((0, 0), (crop.Width, crop.Height));
    }
}
