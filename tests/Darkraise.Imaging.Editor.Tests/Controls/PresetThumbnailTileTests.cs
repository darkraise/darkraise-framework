using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Controls;

[Collection("ThemeManager")]
public sealed class PresetThumbnailTileTests
{
    public PresetThumbnailTileTests() => ThemeInitializer.Initialize();

    private static ThumbnailBitmap Picture() =>
        new()
        {
            Width = 2,
            Height = 1,
            Bgra = new byte[] { 10, 20, 30, 255, 40, 50, 60, 128 },
            HasContent = true,
        };

    [Fact]
    public void TheTileIsAsTallAsItsPictureAndCaption() =>
        Assert.Equal(EditorMetrics.PresetTileImageH + EditorMetrics.PresetCaptionH, new PresetThumbnailTile().Height);

    [Fact]
    public void TheCaptionIsPaintedUnderThePicture()
    {
        var tile = new PresetThumbnailTile { Caption = "Vivid", Width = EditorMetrics.PresetTileLargeW };
        var ctx = new RecordingDrawingContext();

        tile.PaintTile(ctx, new Rectangle(0, 0, EditorMetrics.PresetTileLargeW, tile.Height));

        var caption = Assert.Single(ctx.Texts);
        Assert.Equal("Vivid", caption.Value);
        Assert.Equal(EditorMetrics.PresetTileImageH, caption.Y);
        Assert.Equal(ThemeManager.Current.ForegroundMuted, caption.Color);
    }

    [Fact]
    public void APictureIsKeptOnlyWhenItHasContent()
    {
        var tile = new PresetThumbnailTile();
        Assert.False(tile.HasPictureForTest);

        tile.Thumbnail = Picture();
        Assert.True(tile.HasPictureForTest);

        tile.Thumbnail = ThumbnailBitmap.Glyph;
        Assert.False(tile.HasPictureForTest);
    }

    [Fact]
    public void ThePictureIsPremultipliedForDrawing()
    {
        var premultiplied = PresetThumbnailTile.Premultiply(Picture().Bgra.Span);

        Assert.Equal(new byte[] { 10, 20, 30, 255, 20, 25, 30, 128 }, premultiplied);
    }

    [Fact]
    public void ALeftClickRaisesClick_AndARightClickRaisesOnlyRightClicked()
    {
        var tile = new PresetThumbnailTile();
        int clicks = 0,
            rightClicks = 0;
        tile.Click += () => clicks++;
        tile.RightClicked += () => rightClicks++;

        tile.ClickForTest();
        tile.RightClickForTest();

        Assert.Equal(1, clicks);
        Assert.Equal(1, rightClicks);
    }

    [Fact]
    public void ARightReleaseOutsideTheTile_RaisesNoRightClicked()
    {
        var tile = new PresetThumbnailTile();
        int rightClicks = 0;
        tile.RightClicked += () => rightClicks++;

        tile.RightReleaseOutsideForTest();
        Assert.Equal(0, rightClicks);

        tile.RightClickForTest();
        Assert.Equal(1, rightClicks);
    }

    [Fact]
    public void HoverRaisesEnterAndLeave()
    {
        var tile = new PresetThumbnailTile();
        var seen = new List<string>();
        tile.MouseEntered += () => seen.Add("enter");
        tile.MouseExited += () => seen.Add("leave");

        tile.EnterForTest();
        tile.LeaveForTest();

        Assert.Equal(["enter", "leave"], seen);
    }

    [Fact]
    public void TheTileTakesKeyboardFocus() => Assert.True(new PresetThumbnailTile().Focusable);

    private static object? CallControl(PresetThumbnailTile tile, string method, int keyCode) =>
        typeof(Darkraise.Win32UI.Controls.Control)
            .GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(tile, [keyCode]);

    private static int Invalidations(PresetThumbnailTile tile) =>
        (int)
            typeof(Darkraise.Win32UI.Controls.Control)
                .GetProperty(
                    "InvalidateCountForTest",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                )!
                .GetValue(tile)!;

    [Fact]
    public void EnterClicksTheTile()
    {
        var tile = new PresetThumbnailTile();
        int clicks = 0;
        tile.Click += () => clicks++;

        Assert.True((bool)CallControl(tile, "OnKeyDown", 0x0D)!);

        Assert.Equal(1, clicks);
    }

    [Fact]
    public void SpaceClicksTheTileOnItsRelease()
    {
        var tile = new PresetThumbnailTile();
        int clicks = 0;
        tile.Click += () => clicks++;

        Assert.True((bool)CallControl(tile, "OnKeyDown", 0x20)!);
        Assert.Equal(0, clicks);

        CallControl(tile, "OnKeyUp", 0x20);
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void TheTileShowsTheHandCursor() =>
        Assert.Equal(Darkraise.Win32UI.Controls.CursorType.Hand, new PresetThumbnailTile().Cursor);

    [Fact]
    public void ANewCaptionRepaints_AndTheSameCaptionDoesNot()
    {
        var tile = new PresetThumbnailTile();
        int before = Invalidations(tile);

        tile.Caption = "Vivid";
        Assert.Equal(before + 1, Invalidations(tile));

        tile.Caption = "Vivid";
        Assert.Equal(before + 1, Invalidations(tile));
    }

    [Fact]
    public void ANewPictureRepaints_AndTheSamePictureDoesNot()
    {
        var tile = new PresetThumbnailTile();
        var picture = Picture();
        int before = Invalidations(tile);

        tile.Thumbnail = picture;
        Assert.Equal(before + 1, Invalidations(tile));

        tile.Thumbnail = picture;
        Assert.Equal(before + 1, Invalidations(tile));
    }

    private static void Set(PresetThumbnailTile tile, string property, bool value) =>
        typeof(Darkraise.Win32UI.Controls.Control).GetProperty(property)!.SetValue(tile, value);

    private static RecordingDrawingContext Paint(PresetThumbnailTile tile)
    {
        var ctx = new RecordingDrawingContext();
        tile.PaintTile(ctx, new Rectangle(0, 0, EditorMetrics.PresetTileLargeW, tile.Height));
        return ctx;
    }

    [Fact]
    public void WithoutAPicture_TheImageAreaIsTheSunkenSurfaceAndNothingIsDrawnOverIt()
    {
        var ctx = Paint(new PresetThumbnailTile { Caption = "Vivid" });

        var well = Assert.Single(ctx.RoundedFills);
        Assert.Equal(ThemeManager.Current.SurfaceSunken, well.Color);
        Assert.Equal(EditorMetrics.PresetTileImageH, well.H);
        Assert.Empty(ctx.Images);
    }

    [Fact]
    public void APictureIsDrawnPremultipliedAndFittedCentredInTheImageArea()
    {
        var tile = new PresetThumbnailTile { Thumbnail = Picture() };

        var image = Assert.Single(Paint(tile).Images);

        Assert.Equal(new byte[] { 10, 20, 30, 255, 20, 25, 30, 128 }, image.Pixels);
        Assert.Equal((2, 1), (image.Width, image.Height));
        float scale = EditorMetrics.PresetTileLargeW / 2f;
        Assert.Equal(EditorMetrics.PresetTileLargeW, image.W);
        Assert.Equal(scale, image.H);
        Assert.Equal(0f, image.X);
        Assert.Equal((EditorMetrics.PresetTileImageH - scale) / 2f, image.Y);
    }

    [Fact]
    public void ATallPictureIsFittedByItsHeight()
    {
        var tall = new ThumbnailBitmap
        {
            Width = 1,
            Height = 2,
            Bgra = new byte[8],
            HasContent = true,
        };

        var image = Assert.Single(Paint(new PresetThumbnailTile { Thumbnail = tall }).Images);

        Assert.Equal(EditorMetrics.PresetTileImageH / 2f, image.W);
        Assert.Equal(EditorMetrics.PresetTileImageH, image.H);
        Assert.Equal((EditorMetrics.PresetTileLargeW - image.W) / 2f, image.X);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 4)]
    [InlineData(4, 0)]
    public void AZeroSizePicture_PaintsAsEmpty(int width, int height)
    {
        var empty = new ThumbnailBitmap
        {
            Width = width,
            Height = height,
            Bgra = Array.Empty<byte>(),
            HasContent = true,
        };
        var tile = new PresetThumbnailTile { Thumbnail = empty };

        Assert.False(tile.HasPictureForTest);
        Assert.Empty(Paint(tile).Images);
    }

    [Fact]
    public void TheOutlineIsSubtle_ThenHover_ThenAThickFocusStroke()
    {
        var tile = new PresetThumbnailTile();
        var tokens = ThemeManager.Current;

        var rest = Assert.Single(Paint(tile).RoundedOutlines);
        Assert.Equal((tokens.BorderSubtle, 1f), (rest.Color, rest.Thickness));

        Set(tile, nameof(tile.IsHovered), true);
        var hover = Assert.Single(Paint(tile).RoundedOutlines);
        Assert.Equal((tokens.BorderHover, 1f), (hover.Color, hover.Thickness));

        Set(tile, nameof(tile.IsFocusVisible), true);
        var focus = Assert.Single(Paint(tile).RoundedOutlines);
        Assert.Equal((tokens.BorderFocus, 2f), (focus.Color, focus.Thickness));
    }

    [Fact]
    public void HoverBrightensTheCaption()
    {
        var tile = new PresetThumbnailTile { Caption = "Vivid" };
        Set(tile, nameof(tile.IsHovered), true);

        Assert.Equal(ThemeManager.Current.Foreground, Assert.Single(Paint(tile).Texts).Color);
    }

    [Fact]
    public void ARightClickOnlyReleasesRightClicked_ALeftReleaseDoesNot()
    {
        var tile = new PresetThumbnailTile();
        int rightClicks = 0;
        tile.RightClicked += () => rightClicks++;

        typeof(PresetThumbnailTile)
            .GetMethod("OnMouseUp", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(tile, [Darkraise.Win32UI.Controls.MouseButton.Left, 0, 0]);

        Assert.Equal(0, rightClicks);
    }
}
