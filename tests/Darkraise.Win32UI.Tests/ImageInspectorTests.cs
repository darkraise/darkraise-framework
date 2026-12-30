namespace Darkraise.Win32UI.Tests;

using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The inspector under test has no border and, unless a test asks for it, no readout strip, so its canvas is its
/// bounds: 200 by 200 at a UI scale of 1, where one logical unit is one device pixel.
/// </summary>
[Collection("ThemeManager")]
public class ImageInspectorTests
{
    private const int VkSpace = 0x20;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int Vk0 = 0x30;
    private const int Vk1 = 0x31;
    private const int VkPlus = 0xBB;
    private const int VkComma = 0xBC;
    private const int VkMinus = 0xBD;
    private const int VkPeriod = 0xBE;

    public ImageInspectorTests() => ThemeManager.Initialize();

    private static ImageInspector Make(int width = 200, int height = 200, bool readout = false)
    {
        var inspector = new ImageInspector
        {
            Width = width,
            Height = height,
            ShowReadout = readout,
        };
        inspector.IsVisualNode = true;
        inspector.ArrangeOverride(new Rectangle(0, 0, width, height));
        return inspector;
    }

    private static byte[] Solid(int width, int height, byte b = 0, byte g = 0, byte r = 0, byte a = 255)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (b, g, r, a);
        return pixels;
    }

    private static ImageInspector WithImage(int imageWidth, int imageHeight, bool readout = false)
    {
        var inspector = Make(readout: readout);
        inspector.SetImage(Solid(imageWidth, imageHeight), imageWidth, imageHeight);
        return inspector;
    }

    private static RecordingDrawingContext Paint(ImageInspector inspector)
    {
        var ctx = new RecordingDrawingContext();
        inspector.PaintContentForTest(ctx, inspector.LocalContentBox());
        return ctx;
    }

    private static (float X, float Y, float W, float H) ImageRect(ImageInspector inspector)
    {
        var image = Assert.Single(Paint(inspector).Images);
        return (image.DestX, image.DestY, image.DestW, image.DestH);
    }

    private static ImageInspectorFrame[] Frames(params int[] delaysMs) =>
        [
            .. delaysMs.Select(
                (delay, index) => new ImageInspectorFrame(Solid(2, 2, r: (byte)(index + 1)), TimeSpan.FromMilliseconds(delay))
            ),
        ];

    private static void Tick(ImageInspector inspector, float ms) => ((IFrameTickable)inspector).OnFrameTick(ms);

    // ── The viewport's arithmetic ──

    [Theory]
    [InlineData(400, 200, 200, 200, 1f, 0.5f)]
    [InlineData(100, 400, 200, 200, 1f, 0.5f)]
    [InlineData(16, 16, 200, 200, 1f, 1f)]
    [InlineData(400, 200, 200, 200, 2f, 1f)]
    public void FitScale_ShowsTheWholeImage_AndNeverEnlargesIt(
        int imageWidth,
        int imageHeight,
        int boxWidth,
        int boxHeight,
        float uiScale,
        float expected
    ) => Assert.Equal(expected, InspectorViewport.FitScale(imageWidth, imageHeight, boxWidth, boxHeight, uiScale), 4);

    [Theory]
    [InlineData(1f, 30f, 30f, 40f, 40f)]
    [InlineData(2f, 40f, 40f, 20f, 20f)]
    public void DrawRect_PutsTheCentrePointInTheMiddleOfTheBox(float uiScale, float x, float y, float width, float height)
    {
        var viewport = new InspectorViewport(Scale: 2f, CenterX: 10f, CenterY: 10f);

        var rect = viewport.DrawRect(20, 20, new Rectangle(0, 0, 100, 100), uiScale);

        Assert.Equal((x, y, width, height), (rect.X, rect.Y, rect.Width, rect.Height));
    }

    [Fact]
    public void AnImageThinnerThanOneDevicePixelAtItsScale_IsDrawnOneDevicePixelThick()
    {
        var viewport = new InspectorViewport(0.05f, 2000f, 0.5f);

        var rect = viewport.DrawRect(4000, 1, new Rectangle(0, 0, 200, 200), 2f);

        // At a UI scale of 2 one device pixel is half a logical unit.
        Assert.Equal((100f, 0.5f), (rect.Width, rect.Height));
    }

    [Theory]
    [InlineData(4f, 0f, 0f, 12.5f, 12.5f)]
    [InlineData(4f, 99f, 50f, 87.5f, 50f)]
    [InlineData(0.5f, 3f, 99f, 50f, 50f)]
    public void Clamp_KeepsALargerImageOverTheWholeBox_AndCentresASmallerOne(
        float scale,
        float centerX,
        float centerY,
        float expectedX,
        float expectedY
    )
    {
        var clamped = new InspectorViewport(scale, centerX, centerY).Clamp(100, 100, new Rectangle(0, 0, 100, 100), 1f);

        Assert.Equal((expectedX, expectedY), (clamped.CenterX, clamped.CenterY));
    }

    [Fact]
    public void ZoomAt_KeepsTheImagePointUnderThePointer()
    {
        var box = new Rectangle(0, 0, 100, 100);
        var viewport = new InspectorViewport(1f, 50f, 50f);

        var zoomed = viewport.ZoomAt(4f, 25f, 25f, 100, 100, box, 1f);

        Assert.Equal((25f, 25f), zoomed.ViewToImage(25f, 25f, box, 1f));
        Assert.Equal(4f, zoomed.Scale);
    }

    [Theory]
    [InlineData(1f, true, 1.5f)]
    [InlineData(1f, false, 0.75f)]
    [InlineData(0.9f, true, 1f)]
    [InlineData(0.3f, true, 0.5f)]
    [InlineData(64f, true, 64f)]
    [InlineData(0.03f, false, 0.02f)]
    [InlineData(0.02f, false, 0.02f)]
    public void NextScale_StepsAlongTheLadder_BetweenTheSmallestScaleAndSixtyFour(float current, bool larger, float expected) =>
        Assert.Equal(expected, InspectorViewport.NextScale(current, larger, smallest: 0.02f), 4);

    // ── Channels ──

    [Theory]
    [InlineData(ImageChannel.Red, 80)]
    [InlineData(ImageChannel.Green, 40)]
    [InlineData(ImageChannel.Blue, 20)]
    [InlineData(ImageChannel.Alpha, 128)]
    public void AChannelView_IsThatChannelAsOpaqueGrey_WithTheColourNotPremultiplied(ImageChannel channel, byte grey)
    {
        // Straight (R 80, G 40, B 20) at alpha 128, stored premultiplied.
        byte[] pixels = [10, 20, 40, 128, 0, 0, 0, 0];

        byte[] shown = ImageChannelView.Extract(pixels, channel);

        Assert.Equal(new[] { grey, grey, grey, (byte)255 }, shown[..4]);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, shown[4..]);
    }

    [Fact]
    public void TheChannel_ChoosesThePixelsTheInspectorDraws()
    {
        var inspector = Make();
        byte[] pixels = Solid(2, 2, b: 10, g: 20, r: 40, a: 128);
        inspector.SetImage(pixels, 2, 2);
        Assert.Same(pixels, inspector.ShownPixelsForTest);

        inspector.Channel = ImageChannel.Red;
        Assert.Equal(ImageChannelView.Extract(pixels, ImageChannel.Red), inspector.ShownPixelsForTest);

        inspector.Channel = ImageChannel.All;
        Assert.Same(pixels, inspector.ShownPixelsForTest);
    }

    // ── Fit, actual size and zoom ──

    [Fact]
    public void ANewImage_IsFittedAndCentred()
    {
        var inspector = WithImage(400, 200);

        Assert.True(inspector.IsFit);
        Assert.Equal(0.5f, inspector.Scale, 4);
        Assert.Equal((0f, 50f, 200f, 100f), ImageRect(inspector));
    }

    [Fact]
    public void ActualSize_DrawsOneImagePixelOnOneDevicePixel()
    {
        var inspector = WithImage(400, 200);

        inspector.ZoomToActualSize();

        Assert.False(inspector.IsFit);
        Assert.Equal(1f, inspector.Scale, 4);
        Assert.Equal((-100f, 0f, 400f, 200f), ImageRect(inspector));
    }

    [Fact]
    public void AFittedImage_FollowsTheSizeOfTheControl_AndAZoomedOneKeepsItsScale()
    {
        var inspector = WithImage(400, 200);
        inspector.ArrangeOverride(new Rectangle(0, 0, 100, 100));
        Assert.Equal(0.25f, inspector.Scale, 4);

        inspector.ZoomToActualSize();
        inspector.ArrangeOverride(new Rectangle(0, 0, 200, 200));
        Assert.Equal(1f, inspector.Scale, 4);
    }

    [Theory]
    [InlineData(VkPlus, 0.75f, false)]
    [InlineData(VkMinus, 0.25f, false)]
    [InlineData(Vk1, 1f, false)]
    [InlineData(Vk0, 0.5f, true)]
    public void TheZoomKeys_StepInAndOut_ShowActualSize_AndFit(int key, float scale, bool fit)
    {
        var inspector = WithImage(400, 200);
        if (key == Vk0)
            inspector.ZoomToActualSize();

        Assert.True(inspector.OnKeyDown(key));

        Assert.Equal(scale, inspector.Scale, 4);
        Assert.Equal(fit, inspector.IsFit);
    }

    [Fact]
    public void TheWheel_ZoomsAboutThePixelUnderThePointer()
    {
        var inspector = WithImage(400, 200);
        Paint(inspector);
        inspector.OnMouseMove(50, 100);
        Assert.True(inspector.TryViewToImage(50, 100, out float beforeX, out float beforeY));

        bool handled = inspector.OnMouseWheel(new MouseWheelInput(120, Horizontal: false, KeyModifiers.None, 0, 0));

        Assert.True(handled);
        Assert.Equal(0.75f, inspector.Scale, 4);
        Assert.True(inspector.TryViewToImage(50, 100, out float afterX, out float afterY));
        Assert.Equal(beforeX, afterX, 3);
        Assert.Equal(beforeY, afterY, 3);
    }

    [Fact]
    public void ADoubleClick_SwitchesBetweenFitAndActualSize()
    {
        var inspector = WithImage(400, 200);

        inspector.OnMouseDoubleClick(MouseButton.Left, 100, 100);
        Assert.Equal((1f, false), (inspector.Scale, inspector.IsFit));

        inspector.OnMouseDoubleClick(MouseButton.Left, 100, 100);
        Assert.True(inspector.IsFit);
    }

    [Fact]
    public void AChangedView_IsAnnounced_AndAnUnchangedOneIsNot()
    {
        var inspector = WithImage(400, 200);
        int raised = 0;
        inspector.ViewChanged += (_, _) => raised++;

        inspector.ZoomToActualSize();
        inspector.ZoomToActualSize();

        Assert.Equal(1, raised);
    }

    // ── Panning ──

    [Fact]
    public void ADrag_MovesALargerImage_AndStopsAtItsEdge()
    {
        var inspector = WithImage(400, 200);
        inspector.ZoomToActualSize();

        inspector.OnMouseDown(MouseButton.Left, 100, 100);
        inspector.OnMouseMove(130, 100);
        Assert.Equal(-70f, ImageRect(inspector).X);

        inspector.OnMouseMove(900, 100);
        inspector.OnMouseUp(MouseButton.Left, 900, 100);
        Assert.Equal(0f, ImageRect(inspector).X);

        inspector.OnMouseMove(100, 100);
        Assert.Equal(0f, ImageRect(inspector).X);
    }

    [Theory]
    [InlineData(VkLeft, -60f, 0f)]
    [InlineData(VkRight, -140f, 0f)]
    [InlineData(VkUp, -100f, 0f)]
    [InlineData(VkDown, -100f, 0f)]
    public void TheArrowKeys_MoveALargerImageByOneStep_OnlyAlongAnAxisItOverflows(int key, float x, float y)
    {
        var inspector = WithImage(400, 200);
        inspector.ZoomToActualSize();

        Assert.True(inspector.OnKeyDown(key));

        var rect = ImageRect(inspector);
        Assert.Equal((x, y), (rect.X, rect.Y));
    }

    // ── Backdrop and pixel grid ──

    [Fact]
    public void ThePointer_IsTheMoveCursorOverAnImageThatCanBePanned_AndTheArrowOtherwise()
    {
        var inspector = WithImage(400, 400);
        Assert.Equal(CursorType.Arrow, inspector.Cursor);

        inspector.ZoomToActualSize();
        Assert.Equal(CursorType.SizeAll, inspector.Cursor);

        inspector.ZoomToFit();
        Assert.Equal(CursorType.Arrow, inspector.Cursor);

        inspector.ZoomToActualSize();
        inspector.ClearImage();
        Assert.Equal(CursorType.Arrow, inspector.Cursor);
    }

    [Fact]
    public void KeyboardFocus_ShowsTheFocusRing()
    {
        var inspector = WithImage(4, 4);
        Assert.Null(inspector.CurrentBoxStyle.FocusRing);

        inspector.IsFocusVisible = true;

        Assert.Equal(FocusRing.Default(ThemeManager.Current), inspector.CurrentBoxStyle.FocusRing);
    }

    [Fact]
    public void ASolidBackdrop_FillsTheCanvasWithItsColour_AndTheCheckerboardDoesNot()
    {
        var inspector = WithImage(2, 2);
        Assert.DoesNotContain(Paint(inspector).Rects, r => r is { W: 200f, H: 200f } && r.Color == Color.Black);

        inspector.Backdrop = ImageBackdrop.Black;

        Assert.Contains(
            Paint(inspector).Rects,
            r => r is { Op: "FillRectangle", X: 0f, Y: 0f, W: 200f, H: 200f } && r.Color == Color.Black
        );
    }

    [Theory]
    [InlineData(4, 8f, true, 10)]
    [InlineData(4, 6f, true, 0)]
    [InlineData(4, 8f, false, 0)]
    [InlineData(1000, 8f, true, 50)]
    public void ThePixelGrid_IsDrawnFromEightDevicePixelsAnImagePixel_OverTheVisiblePixelsOnly(
        int side,
        float scale,
        bool show,
        int lines
    )
    {
        var inspector = WithImage(side, side);
        inspector.ShowPixelGrid = show;
        inspector.Scale = scale;

        Assert.Equal(lines, Paint(inspector).Rects.Count(r => r.Op == "DrawLine"));
    }

    // ── Regions ──

    [Fact]
    public void Regions_AreOutlinedOverTheImage_FollowingTheZoom_OverADarkHalo()
    {
        // A 10 x 10 image at 400% is 40 x 40, centred at 80, 80.
        var inspector = WithImage(10, 10);
        inspector.Scale = 4f;
        inspector.Regions = [new RectI(1, 2, 3, 4), new RectI(5, 0, 5, 10)];

        var outlines = Paint(inspector).Rects.Where(r => r.Op == "DrawRectangle").ToList();

        var lines = outlines.Where(r => r.Thickness == 1f).Select(r => (r.X, r.Y, r.W, r.H)).ToList();
        Assert.Equal([(84f, 88f, 12f, 16f), (100f, 80f, 20f, 40f)], lines);
        var halos = outlines.Where(r => r.Thickness > 1f).ToList();
        Assert.Equal(2, halos.Count);
        Assert.All(halos, halo => Assert.True(halo.Color.R < 64 && halo.Color.G < 64 && halo.Color.B < 64));
    }

    [Fact]
    public void Regions_OutsideTheCanvas_AreNotDrawn()
    {
        // A 100 x 100 image at 800% shows its middle 25 x 25 pixels.
        var inspector = WithImage(100, 100);
        inspector.Scale = 8f;
        inspector.Regions = [new RectI(0, 0, 4, 4), new RectI(48, 48, 4, 4), new RectI(96, 96, 4, 4)];

        Assert.Single(Paint(inspector).Rects, r => r.Op == "DrawRectangle" && r.Thickness == 1f);
    }

    [Fact]
    public void Regions_AreNumberedInTheirOrder_WhenWideEnoughOnScreen()
    {
        var inspector = WithImage(10, 10);
        inspector.Scale = 4f;
        // 32 and 8 device pixels wide: only the first has room for its number.
        inspector.Regions = [new RectI(0, 0, 8, 2), new RectI(0, 4, 2, 2)];

        var numbers = Paint(inspector).Texts.Select(t => t.Text).ToList();

        Assert.Equal(["0"], numbers);
    }

    // unity-sprites UI-1: a bordered sprite's border lines run under its number, never through it.
    [Fact]
    public void ARegionsNumber_IsDrawnOverItsGuidesBorderLines()
    {
        var inspector = WithImage(10, 10);
        inspector.ShowPixelGrid = false;
        inspector.Scale = 4f;
        inspector.Regions = [new RectI(0, 0, 8, 8)];
        inspector.Guides = [new RegionGuide(new RectI(0, 0, 8, 8)) { BorderLeft = 1, BorderTop = 1 }];

        var ctx = Paint(inspector);

        int lastGuide = ctx.Rects.Where(r => r.Op == "DrawLine").Max(r => r.Sequence);
        var plate = Assert.Single(ctx.Rects, r => r.Op == "FillRectangle" && r.X == 80f && r.Y == 80f);
        Assert.True(plate.Sequence > lastGuide, "the number's plate is drawn before a border line");
        Assert.True(Assert.Single(ctx.Texts, t => t.Text == "0").Sequence > plate.Sequence);
        Assert.True(ctx.Rects.Where(r => r.Op == "DrawRectangle").Max(r => r.Sequence) < lastGuide, "outlines go under");
    }

    [Fact]
    public void SettingRegions_Repaints_AndNoRegionsDrawNothing()
    {
        var inspector = WithImage(10, 10);
        int before = inspector.InvalidateCountForTest;

        inspector.Regions = [new RectI(0, 0, 2, 2)];
        Assert.True(inspector.InvalidateCountForTest > before);

        inspector.Regions = [];
        Assert.DoesNotContain(Paint(inspector).Rects, r => r.Op == "DrawRectangle");
    }

    // ── Guides ──

    [Fact]
    public void Guides_DrawTheirBorderLinesInsideTheirBounds_FollowingTheZoom_AndSkipZeroSides()
    {
        // A 10 x 10 image at 400% is 40 x 40, centred at 80, 80.
        var inspector = WithImage(10, 10);
        inspector.ShowPixelGrid = false;
        inspector.Scale = 4f;
        inspector.Guides =
        [
            new RegionGuide(new RectI(1, 2, 8, 6))
            {
                BorderLeft = 1,
                BorderTop = 2,
                BorderRight = 1.5,
            },
        ];

        var lines = Paint(inspector)
            .Rects.Where(r => r.Op == "DrawLine" && r.Thickness == 1f)
            .Select(r => (r.X, r.Y, r.W, r.H))
            .ToList();

        Assert.Equal(3, lines.Count);
        Assert.Contains((88f, 88f, 0f, 24f), lines);
        Assert.Contains((110f, 88f, 0f, 24f), lines);
        Assert.Contains((84f, 96f, 32f, 0f), lines);
    }

    [Fact]
    public void Guides_MarkTheirPivotWithARingOverADarkHalo()
    {
        var inspector = WithImage(10, 10);
        inspector.Scale = 4f;
        inspector.Guides = [new RegionGuide(new RectI(0, 0, 10, 10)) { Pivot = new PointD(5, 2.5) }];

        var rings = Paint(inspector).Rects.Where(r => r.Op == "DrawEllipse").ToList();

        var ring = Assert.Single(rings, r => r.Thickness == 1f);
        Assert.Equal(100f, ring.X + (ring.W / 2f), 3);
        Assert.Equal(90f, ring.Y + (ring.H / 2f), 3);
        Assert.Contains(rings, r => r.Thickness > 1f && r.Color.R < 64 && r.Color.G < 64 && r.Color.B < 64);
    }

    [Fact]
    public void Guides_OutsideTheCanvas_AreNotDrawn()
    {
        var inspector = WithImage(100, 100);
        inspector.Scale = 8f;
        inspector.Guides =
        [
            new RegionGuide(new RectI(0, 0, 4, 4)) { Pivot = new PointD(2, 2) },
            new RegionGuide(new RectI(48, 48, 4, 4)) { Pivot = new PointD(50, 50) },
        ];

        Assert.Single(Paint(inspector).Rects, r => r.Op == "DrawEllipse" && r.Thickness == 1f);
    }

    [Fact]
    public void SettingGuides_Repaints_AndRejectsNull()
    {
        var inspector = WithImage(10, 10);
        int before = inspector.InvalidateCountForTest;

        inspector.Guides = [new RegionGuide(new RectI(0, 0, 2, 2))];

        Assert.True(inspector.InvalidateCountForTest > before);
        Assert.Throws<ArgumentNullException>(() => inspector.Guides = null!);
    }

    // ── Readout ──

    [Fact]
    public void TheReadout_NamesThePixelUnderThePointerWithItsStraightColour_AndTheImageSizeOtherwise()
    {
        var inspector = Make();
        inspector.SetImage(Solid(2, 2, b: 10, g: 20, r: 40, a: 128), 2, 2);
        inspector.Scale = 64f;
        Paint(inspector);
        int raised = 0;
        inspector.PointerPixelChanged += (_, _) => raised++;
        Assert.Equal("2 × 2", inspector.ReadoutText);

        inspector.OnMouseMove(150, 40);
        inspector.OnMouseMove(151, 41);

        Assert.Equal(new ImageInspectorPixel(1, 0, 80, 40, 20, 128), inspector.PointerPixel);
        Assert.Equal("1, 0 · R 80 G 40 B 20 A 128", inspector.ReadoutText);
        Assert.Equal(1, raised);

        inspector.OnMouseMove(5, 5);
        Assert.Null(inspector.PointerPixel);
        inspector.OnMouseMove(150, 40);
        inspector.OnMouseLeave();
        Assert.Null(inspector.PointerPixel);
        Assert.Equal(4, raised);
    }

    [Theory]
    [InlineData(0.5f, "50%")]
    [InlineData(1f, "100%")]
    [InlineData(64f, "6400%")]
    [InlineData(0.0333f, "3.3%")]
    public void TheZoomText_IsThePercentageOfActualSize(float scale, string text)
    {
        var inspector = WithImage(8000, 1);
        inspector.Scale = scale;

        Assert.Equal(text, inspector.ZoomText);
    }

    [Fact]
    public void TheReadoutStrip_ShowsBothTexts_BelowACanvasThatIsShorterByIt()
    {
        var inspector = WithImage(400, 200, readout: true);
        int strip = ThemeManager.Current.CellSm;

        var ctx = Paint(inspector);

        Assert.Contains(ctx.Texts, t => t.Text == "400 × 200");
        Assert.Contains(ctx.Texts, t => t.Text == "50%");
        var image = Assert.Single(ctx.Images);
        Assert.Equal((200 - strip - 100) / 2f, image.DestY);
    }

    // ── Empty ──

    [Fact]
    public void WithoutAnImage_TheInspectorSaysSo_AndTakesNoKeyOrWheel()
    {
        var inspector = Make(readout: true);
        inspector.EmptyText = "Nothing to inspect";

        var ctx = Paint(inspector);

        Assert.Empty(ctx.Images);
        Assert.Equal("Nothing to inspect", Assert.Single(ctx.Texts).Text);
        Assert.False(inspector.OnKeyDown(VkPlus));
        Assert.False(inspector.OnMouseWheel(new MouseWheelInput(120, Horizontal: false, KeyModifiers.None, 0, 0)));
        Assert.Equal("", inspector.ReadoutText);
    }

    // ── Frames ──

    [Fact]
    public void Frames_PlayByEachFramesOwnDelay_AndStartAgainAfterTheLast()
    {
        var inspector = Make();
        var frames = Frames(100, 200, 100);
        inspector.SetFrames(frames, 2, 2);
        Assert.True(inspector.IsPlaying);
        Assert.Equal(3, inspector.FrameCount);

        Tick(inspector, 99);
        Assert.Equal(0, inspector.FrameIndex);
        Tick(inspector, 1);
        Assert.Equal(1, inspector.FrameIndex);
        Assert.Same(frames[1].Pixels, inspector.ShownPixelsForTest);
        Tick(inspector, 200);
        Assert.Equal(2, inspector.FrameIndex);
        Tick(inspector, 100);
        Assert.Equal(0, inspector.FrameIndex);
    }

    [Fact]
    public void ALoopCount_EndsThePlaybackOnTheLastFrame()
    {
        var inspector = Make();
        inspector.SetFrames(Frames(100, 100), 2, 2, loopCount: 2);

        Tick(inspector, 350);
        Assert.Equal((1, true), (inspector.FrameIndex, inspector.IsPlaying));

        Tick(inspector, 100);
        Assert.Equal((1, false), (inspector.FrameIndex, inspector.IsPlaying));
    }

    [Fact]
    public void ADelayOfTenMillisecondsOrLess_ShowsForATenthOfASecond()
    {
        var inspector = Make();
        inspector.SetFrames(Frames(0, 10, 100), 2, 2);

        Tick(inspector, 99);
        Assert.Equal(0, inspector.FrameIndex);
        Tick(inspector, 100);
        Assert.Equal(1, inspector.FrameIndex);
    }

    [Theory]
    [InlineData(VkPeriod, 0, 1)]
    [InlineData(VkPeriod, 2, 0)]
    [InlineData(VkComma, 0, 2)]
    public void TheStepKeys_ShowTheNextOrThePreviousFrame_AroundTheEnds_AndPause(int key, int from, int expected)
    {
        var inspector = Make();
        inspector.SetFrames(Frames(100, 100, 100), 2, 2);
        inspector.FrameIndex = from;
        int raised = 0;
        inspector.PlaybackChanged += (_, _) => raised++;

        Assert.True(inspector.OnKeyDown(key));

        Assert.Equal((expected, false), (inspector.FrameIndex, inspector.IsPlaying));
        Assert.True(raised >= 1);
    }

    [Fact]
    public void Space_PausesAndResumes_AndAStillImageHasNothingToPlay()
    {
        var inspector = Make();
        inspector.SetFrames(Frames(100, 100), 2, 2);

        Assert.True(inspector.OnKeyDown(VkSpace));
        Tick(inspector, 500);
        Assert.Equal((0, false), (inspector.FrameIndex, inspector.IsPlaying));

        Assert.True(inspector.OnKeyDown(VkSpace));
        Assert.True(inspector.IsPlaying);

        var still = WithImage(2, 2);
        Assert.False(still.OnKeyDown(VkSpace));
        still.IsPlaying = true;
        Assert.False(still.IsPlaying);
    }

    [Fact]
    public void AnotherFrame_KeepsTheView_AndAnotherImageIsFittedAgain()
    {
        var inspector = Make();
        inspector.SetFrames(Frames(100, 100), 2, 2);
        inspector.Scale = 16f;

        Tick(inspector, 100);
        Assert.Equal((1, 16f), (inspector.FrameIndex, inspector.Scale));

        inspector.SetImage(Solid(400, 200), 400, 200);
        Assert.True(inspector.IsFit);
        Assert.Equal((1, false), (inspector.FrameCount, inspector.IsPlaying));
    }

    // ── Builder ──

    [Fact]
    public void TheBuilder_SetsTheInspectorsOptions()
    {
        ImageInspector inspector = View.ImageInspector()
            .Backdrop(ImageBackdrop.White)
            .Channel(ImageChannel.Alpha)
            .ShowPixelGrid(false)
            .ShowReadout(false)
            .EmptyText("Pick an image")
            .Build();

        Assert.Equal(ImageBackdrop.White, inspector.Backdrop);
        Assert.Equal(ImageChannel.Alpha, inspector.Channel);
        Assert.False(inspector.ShowPixelGrid);
        Assert.False(inspector.ShowReadout);
        Assert.Equal("Pick an image", inspector.EmptyText);
    }

    // ── Detail ──

    [Fact]
    public void TheVisibleRect_IsTheWholeImage_WhenItFits()
    {
        var inspector = WithImage(100, 50);

        Assert.Equal(new RectD(0, 0, 100, 50), inspector.VisibleImageRect);
    }

    [Fact]
    public void TheVisibleRect_IsThePartInTheCanvas_WhenZoomedIn()
    {
        var inspector = WithImage(100, 100);
        inspector.Scale = 4f;

        Assert.Equal(new RectD(25, 25, 50, 50), inspector.VisibleImageRect);
    }

    [Fact]
    public void ADetailCoveringTheView_IsDrawnInsteadOfTheImage_OverItsPartOfIt()
    {
        var inspector = WithImage(100, 100);
        inspector.Scale = 4f;
        inspector.SetDetail(Solid(240, 240), 240, 240, new RectD(20, 20, 60, 60));

        var image = Assert.Single(Paint(inspector).Images);

        Assert.Equal((240, 240), (image.PixelWidth, image.PixelHeight));
        Assert.Equal((-20f, -20f, 240f, 240f), (image.DestX, image.DestY, image.DestW, image.DestH));
    }

    [Fact]
    public void ADetailThatNoLongerCoversTheView_LeavesTheImageDrawn()
    {
        var inspector = WithImage(100, 100);
        inspector.Scale = 4f;
        inspector.SetDetail(Solid(240, 240), 240, 240, new RectD(20, 20, 60, 60));
        inspector.PanBy(-80f, 0f);

        var image = Assert.Single(Paint(inspector).Images);

        Assert.Equal((100, 100), (image.PixelWidth, image.PixelHeight));
        Assert.True(inspector.HasDetail);
    }

    [Fact]
    public void ANewImage_DropsTheDetail()
    {
        var inspector = WithImage(100, 100);
        inspector.SetDetail(Solid(10, 10), 10, 10, new RectD(0, 0, 100, 100));

        inspector.SetImage(Solid(4, 4), 4, 4);

        Assert.False(inspector.HasDetail);
        Assert.Null(inspector.DetailRect);
    }

    [Fact]
    public void ClearDetail_AndClearImage_DropTheDetail()
    {
        var inspector = WithImage(100, 100);
        inspector.SetDetail(Solid(10, 10), 10, 10, new RectD(0, 0, 100, 100));
        inspector.ClearDetail();
        Assert.False(inspector.HasDetail);

        inspector.SetDetail(Solid(10, 10), 10, 10, new RectD(0, 0, 100, 100));
        inspector.ClearImage();
        Assert.False(inspector.HasDetail);
    }

    [Fact]
    public void ADetail_WithoutAnImage_IsIgnored_AndOneTooSmallIsRefused()
    {
        var inspector = Make();
        inspector.SetDetail(Solid(2, 2), 2, 2, new RectD(0, 0, 1, 1));
        Assert.False(inspector.HasDetail);

        inspector.SetImage(Solid(4, 4), 4, 4);
        Assert.Throws<ArgumentException>(() => inspector.SetDetail(new byte[15], 2, 2, new RectD(0, 0, 1, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => inspector.SetDetail(Solid(2, 2), 2, 2, new RectD(0, 0, 0, 1)));
    }
}
