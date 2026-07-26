namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>Covers the fluent-API gaps closed by the T-7.1 builder parity sweep.</summary>
[Collection("ThemeManager")]
public class BuilderParitySweepTests
{
    public BuilderParitySweepTests() => ThemeManager.Initialize();

    [Fact]
    public void View_Drawer_ChainsTheFullAnatomy()
    {
        var body = View.Label("body").Build();
        var header = View.Label("header").Build();
        var footer = View.Label("footer").Build();

        var drawer = View.Drawer(body, Drawer.DrawerSide.Left)
            .Extent(280)
            .Dismissible(false)
            .ShowCloseButton(false)
            .ShowDragHandle()
            .ScrollBody()
            .Header(header)
            .Footer(footer)
            .BackdropBlur(0f)
            .OpenDuration(TimeSpan.FromMilliseconds(120))
            .CloseDuration(TimeSpan.FromMilliseconds(90))
            .Build();

        Assert.Equal(Drawer.DrawerSide.Left, drawer.Side);
        Assert.Equal(280, drawer.Extent);
        Assert.False(drawer.Dismissible);
        Assert.False(drawer.ShowCloseButton);
        Assert.True(drawer.ShowDragHandle);
        Assert.True(drawer.ScrollBody);
        Assert.Same(header, drawer.Header);
        Assert.Same(footer, drawer.Footer);
        Assert.Equal(0f, drawer.BackdropBlur);
        Assert.Equal(120, drawer.OpenDuration.TotalMilliseconds);
        Assert.Equal(90, drawer.CloseDuration.TotalMilliseconds);
    }

    [Fact]
    public void View_Sheet_BuildsASheetAndKeepsItsDefaults()
    {
        var sheet = View.Sheet(View.Label("body").Build()).Extent(320).Build();

        Assert.Equal(Drawer.DrawerSide.Bottom, sheet.Side);
        Assert.Equal(320, sheet.Extent);
        Assert.True(sheet.ShowDragHandle);
    }

    [Fact]
    public void View_ImageView_ChainsDisplayKnobs()
    {
        var imageView = View.ImageView().SizeMode(ImageSizeMode.Fill).PixelPerfect().ShowCheckerboard(false).AlphaOnly().Build();

        Assert.Equal(ImageSizeMode.Fill, imageView.SizeMode);
        Assert.True(imageView.PixelPerfect);
        Assert.False(imageView.ShowCheckerboard);
        Assert.True(imageView.AlphaOnly);
    }

    [Fact]
    public void View_StatusBar_ChainsLeadingAndTrailingCells()
    {
        var leading = View.Label("12 users").Build();

        var bar = View.StatusBar("Ready").Leading(leading).TextCell("UTF-8").MonoCell("Ln 1, Col 1").Build();

        Assert.Same(leading, bar.Leading);
        Assert.Equal("Ready", bar.Message);
        Assert.Equal(2, bar.Cells.Count);
    }

    [Fact]
    public void View_AvatarGroup_TakesMaxInTheSameCall()
    {
        var group = View.AvatarGroup(
            2,
            Avatar.AvatarSize.Lg,
            new Avatar { Initials = "AB" },
            new Avatar { Initials = "CD" },
            new Avatar { Initials = "EF" }
        );

        Assert.Equal(2, group.Max);
        Assert.Equal(Avatar.AvatarSize.Lg, group.Size);
        Assert.Equal(3, group.Avatars.Count);
    }
}
