using System.Reflection;
using System.Text.Json;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

// Inside Darkraise.Imaging.* the bare name binds to the Darkraise.Imaging.Color namespace first.
using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>Spec §7.1: the surround, the checkerboard inside the document only, and the pixel grid above 800 %.</summary>
[Collection("ThemeManager")]
public sealed class CanvasBackdropTests
{
    private const int LogicalWidth = 800;
    private const int LogicalHeight = 600;

    private static CanvasControl NewCanvas() => new(post: _ => { }) { Width = LogicalWidth, Height = LogicalHeight };

    private static EditorDocument NewDocument(SizeI size) =>
        new(new FakeDocumentSurface { CanvasSize = size }, "photo.jpg", post: action => action());

    private static RecordingDrawingContext PaintContent(CanvasControl canvas)
    {
        var ctx = new RecordingDrawingContext();
        canvas.PaintContentForTest(ctx, new Rectangle(0, 0, canvas.Width, canvas.Height));
        return ctx;
    }

    private static RecordingDrawingContext PaintForeground(CanvasControl canvas)
    {
        var ctx = new RecordingDrawingContext();
        canvas.PaintForegroundForTest(ctx, new Rectangle(0, 0, canvas.Width, canvas.Height));
        return ctx;
    }

    [Fact]
    public async Task TheSurroundFillsTheViewport_AndTheCheckerboardOnlyTheDocument()
    {
        using var canvas = NewCanvas();
        await using var document = NewDocument(new SizeI(400, 300));
        canvas.Workspace = document;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(-200, -150)));

        var fills = PaintContent(canvas).Fills;

        Assert.Equal((0f, 0f, 800f, 600f), (fills[0].X, fills[0].Y, fills[0].W, fills[0].H));
        Assert.Equal(ThemeManager.Current.SurfaceSunken, fills[0].Color);
        Assert.Equal((200f, 150f, 400f, 300f), (fills[1].X, fills[1].Y, fills[1].W, fills[1].H));
        Assert.All(
            fills.Skip(1),
            f =>
            {
                Assert.InRange(f.X, 200f, 600f);
                Assert.InRange(f.X + f.W, 200f, 600f);
                Assert.InRange(f.Y, 150f, 450f);
                Assert.InRange(f.Y + f.H, 150f, 450f);
            }
        );
    }

    [Fact]
    public async Task AtAFractionalPan_TheCheckerboardStartsOnTheDevicePixelThePictureDoes()
    {
        using var canvas = NewCanvas();
        await using var document = NewDocument(new SizeI(400, 300));
        canvas.Workspace = document;
        // The document's edges fall at 200.4, 150.6, 600.4 and 450.6 device pixels; the frame shows it from the first
        // whole pixel at or past each edge.
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(-200.4, -150.6)));

        var fills = PaintContent(canvas).Fills;

        Assert.Equal((201f, 151f, 400f, 300f), (fills[1].X, fills[1].Y, fills[1].W, fills[1].H));
    }

    [Fact]
    public void WithNoDocument_OnlyTheSurroundIsPainted()
    {
        using var canvas = NewCanvas();

        var fill = Assert.Single(PaintContent(canvas).Fills);

        Assert.Equal(ThemeManager.Current.SurfaceSunken, fill.Color);
    }

    [Theory]
    [InlineData(CanvasSurround.Black, (byte)0x00, (byte)0x00, (byte)0x00)]
    [InlineData(CanvasSurround.DarkGrey, (byte)0x28, (byte)0x28, (byte)0x28)]
    [InlineData(CanvasSurround.MediumGrey, (byte)0x80, (byte)0x80, (byte)0x80)]
    [InlineData(CanvasSurround.LightGrey, (byte)0xC8, (byte)0xC8, (byte)0xC8)]
    [InlineData(CanvasSurround.Custom, (byte)0x12, (byte)0x34, (byte)0x56)]
    public void EachSurroundChoice_PaintsItsColor(CanvasSurround surround, byte r, byte g, byte b)
    {
        using var canvas = NewCanvas();
        canvas.ViewOptions = () =>
            new ViewSettings
            {
                Surround = surround,
                CustomSurroundR = 0x12,
                CustomSurroundG = 0x34,
                CustomSurroundB = 0x56,
            };

        var fill = Assert.Single(PaintContent(canvas).Fills);

        Assert.Equal(new Color(r, g, b), fill.Color);
    }

    [Theory]
    [InlineData(CheckerSize.Small, 4f)]
    [InlineData(CheckerSize.Medium, 8f)]
    [InlineData(CheckerSize.Large, 16f)]
    public async Task TheCheckerSquare_FollowsTheSetting(CheckerSize size, float side)
    {
        using var canvas = NewCanvas();
        await using var document = NewDocument(new SizeI(4000, 3000));
        canvas.Workspace = document;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));
        canvas.ViewOptions = () => new ViewSettings { CheckerSize = size };

        var fills = PaintContent(canvas).Fills;

        // [0] the surround, [1] the document's base tone, then the dark squares of the first row.
        Assert.Equal((0f, 0f, side, side), (fills[2].X, fills[2].Y, fills[2].W, fills[2].H));
        Assert.Equal(2 * side, fills[3].X);
    }

    [Fact]
    public async Task TheCheckerboard_IsOneFill_AnchoredToTheControl()
    {
        using var canvas = NewCanvas();
        await using var document = NewDocument(new SizeI(4000, 3000));
        canvas.Workspace = document;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));
        canvas.ViewOptions = () => new ViewSettings { CheckerSize = CheckerSize.Small };

        var board = Assert.Single(PaintContent(canvas).Checkerboards);

        Assert.Equal((0f, 0f, 800f, 600f), (board.X, board.Y, board.W, board.H));
        Assert.Equal((0f, 0f, 4f), (board.OriginX, board.OriginY, board.Square));
        Assert.Equal(ThemeManager.Current.Surface3, board.Base);
        Assert.Equal(ThemeManager.Current.Surface2, board.Alternate);
    }

    [Fact]
    public async Task TheCheckerboard_FollowsTheTheme()
    {
        using var canvas = NewCanvas();
        await using var document = NewDocument(new SizeI(4000, 3000));
        canvas.Workspace = document;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));

        var inDark = PaintContent(canvas).Fills[1].Color;
        Assert.Equal(ThemeManager.Current.Surface3, inDark);

        ThemeManager.SetTheme(AppTheme.Light);
        try
        {
            var inLight = PaintContent(canvas).Fills[1].Color;

            Assert.Equal(ThemeManager.Current.Surface3, inLight);
            Assert.True(inLight.R + inLight.G + inLight.B > inDark.R + inDark.G + inDark.B);
        }
        finally
        {
            ThemeManager.SetTheme(AppTheme.Dark);
        }
    }

    // A dark and a light line side by side: whichever the pixel under them is close to, one of the two still shows.
    private static bool IsDarkInk(RecordingDrawingContext.Fill f) => f.Color.R < 0x40 && f.Color.A >= 0x50;

    private static bool IsLightInk(RecordingDrawingContext.Fill f) => f.Color.R > 0xC0 && f.Color.A >= 0x50;

    [Fact]
    public async Task ThePixelGrid_AppearsOnlyAbove800Percent_AndOnlyWhileOn()
    {
        using var canvas = NewCanvas();
        await using var document = NewDocument(new SizeI(4000, 3000));
        canvas.Workspace = document;

        canvas.ApplyView(new CanvasViewState(8.0, new PointD(0, 0)));

        Assert.Empty(PaintForeground(canvas).Fills);

        canvas.ApplyView(new CanvasViewState(12.0, new PointD(0, 0)));
        var fills = PaintForeground(canvas).Fills;

        // 800 x 600 at 1200 %: document columns 0 to 67 and rows 0 to 50 are in view, so 68 and 51 boundaries.
        var vertical = fills.Where(f => f.W == 1f && f.H > 1f).ToList();
        var horizontal = fills.Where(f => f.H == 1f && f.W > 1f).ToList();
        Assert.Equal(68, vertical.Count(IsDarkInk));
        Assert.Equal(68, vertical.Count(IsLightInk));
        Assert.Equal(51, horizontal.Count(IsDarkInk));
        Assert.Equal(51, horizontal.Count(IsLightInk));
        Assert.Contains(vertical, f => f.X == 12f && IsDarkInk(f));
        Assert.Contains(vertical, f => f.X == 13f && IsLightInk(f));

        canvas.ViewOptions = () => new ViewSettings { PixelGrid = false };

        Assert.Empty(PaintForeground(canvas).Fills);
    }

    [Fact]
    public async Task ThePixelGrid_StaysInsideThePicture_AtItsRightAndBottomEdges()
    {
        using var canvas = NewCanvas();
        await using var document = NewDocument(new SizeI(50, 40));
        canvas.Workspace = document;
        // 1200 %: the picture is 600 x 480 device pixels from the corner, inside the 800 x 600 canvas.
        canvas.ApplyView(new CanvasViewState(12.0, new PointD(0, 0)));

        var fills = PaintForeground(canvas).Fills;

        Assert.DoesNotContain(fills, f => f.X + f.W > 600f || f.Y + f.H > 480f);
        Assert.Equal(50, fills.Count(f => f.W == 1f && f.H > 1f && IsDarkInk(f)));
        Assert.Equal(40, fills.Count(f => f.H == 1f && f.W > 1f && IsDarkInk(f)));
    }

    private static Window WindowAtScale(float scale)
    {
        var window = new Window();
        typeof(Window).GetMethod("SetScalesForTest", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [scale, 1f]);
        return window;
    }

    private static CanvasControl CanvasIn(Window window)
    {
        var canvas = NewCanvas();
        window.Add(canvas);
        // Placed by hand: a window that is never shown has no client size to lay its child out in.
        canvas.ArrangeOverride(new Rectangle(0, 0, LogicalWidth, LogicalHeight));
        return canvas;
    }

    [Fact]
    public async Task AtTwiceTheDpi_TheDocumentAndTheCheckerSquaresAreMeasuredInDevicePixels()
    {
        using var window = WindowAtScale(2f);
        using var canvas = CanvasIn(window);
        await using var document = NewDocument(new SizeI(400, 300));
        canvas.Workspace = document;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(-200, -150)));

        var fills = PaintContent(canvas).Fills;

        // 1600 x 1200 device pixels: the document is 200 x 150 DIPs at (100, 75), and an 8-device-pixel square is 4.
        Assert.Equal((0f, 0f, 800f, 600f), (fills[0].X, fills[0].Y, fills[0].W, fills[0].H));
        Assert.Equal((100f, 75f, 200f, 150f), (fills[1].X, fills[1].Y, fills[1].W, fills[1].H));
        // Row 18 starts at y 72 and column 26 at x 104 on the control's 4-DIP lattice.
        Assert.Equal((104f, 75f, 4f, 1f), (fills[2].X, fills[2].Y, fills[2].W, fills[2].H));
    }

    [Fact]
    public async Task AtTwiceTheDpi_ThePixelGridLinesAreOneDevicePixelWide()
    {
        using var window = WindowAtScale(2f);
        using var canvas = CanvasIn(window);
        await using var document = NewDocument(new SizeI(4000, 3000));
        canvas.Workspace = document;

        canvas.ApplyView(new CanvasViewState(12.0, new PointD(0, 0)));
        var fills = PaintForeground(canvas).Fills;

        // 1600 x 1200 device pixels at 1200 %: document columns 0 to 134 and rows 0 to 100 are boundaries in view.
        var vertical = fills.Where(f => f.W == 0.5f && f.H > 1f).ToList();
        var horizontal = fills.Where(f => f.H == 0.5f && f.W > 1f).ToList();
        Assert.Equal(135, vertical.Count(IsDarkInk));
        Assert.Equal(135, vertical.Count(IsLightInk));
        Assert.Equal(101, horizontal.Count(IsDarkInk));
        Assert.Equal(101, horizontal.Count(IsLightInk));
        Assert.Contains(vertical, f => f.X == 6f && IsDarkInk(f));
        Assert.Contains(vertical, f => f.X == 6.5f && IsLightInk(f));
    }

    [Fact]
    public async Task MidPan_TheCheckerboardSitsWhereTheShiftedFrameLands_OnTheControlsLattice()
    {
        var posted = new Queue<Action>();
        using var canvas = new CanvasControl(posted.Enqueue) { Width = LogicalWidth, Height = LogicalHeight };
        var surface = new FakeDocumentSurface { CanvasSize = new SizeI(400, 300) };
        await using var document = new EditorDocument(surface, "photo.jpg", post: action => action());
        canvas.Workspace = document;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(-200, -150)));
        surface.Frames!.Emit(new FakeFramePayload(new byte[4], 4, new RectI(0, 0, 1, 1)));
        posted.Dequeue()();

        canvas.ApplyView(new CanvasViewState(1.0, new PointD(-210, -170)));
        // The bitmap still holds the frame rendered at (-200, -150); the blit shifts it by the pending pan.
        Assert.Equal(10.0, canvas.PendingPanOffset.X, 9);
        Assert.Equal(20.0, canvas.PendingPanOffset.Y, 9);

        var fills = PaintContent(canvas).Fills;

        Assert.Equal((210f, 170f, 400f, 300f), (fills[1].X, fills[1].Y, fills[1].W, fills[1].H));
        // Row 21 starts at y 168 and column 27 at x 216 on the control's 8-pixel lattice, not the document's.
        Assert.Equal((216f, 170f, 8f, 6f), (fills[2].X, fills[2].Y, fills[2].W, fills[2].H));
    }

    [Fact]
    public void TheCanvasViewSettings_RoundTripThroughJson_AndAnOldFileLoadsTheDefaults()
    {
        var original = new ViewSettings
        {
            Surround = CanvasSurround.Custom,
            CustomSurroundR = 1,
            CustomSurroundG = 2,
            CustomSurroundB = 3,
            CheckerSize = CheckerSize.Large,
            PixelGrid = false,
        };

        Assert.Equal(original, JsonSerializer.Deserialize<ViewSettings>(JsonSerializer.Serialize(original)));

        var old = JsonSerializer.Deserialize<ViewSettings>("""{"RulerUnits":"Pixels","GridVisible":true}""")!;

        Assert.Equal(CanvasSurround.FollowTheme, old.Surround);
        Assert.Equal(CheckerSize.Medium, old.CheckerSize);
        Assert.True(old.PixelGrid);
        Assert.Equal(((byte)0x80, (byte)0x80, (byte)0x80), (old.CustomSurroundR, old.CustomSurroundG, old.CustomSurroundB));
        Assert.True(old.GridVisible);
        Assert.Equal(CanvasSurround.FollowTheme, JsonSerializer.Deserialize<ViewSettings>("""{"Surround":"Purple"}""")!.Surround);
    }
}
