using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Tests.Automation.Capture;

public class CaptureGeometryTests
{
    static readonly AutoRect Monitor = new(0, 0, 1000, 800);
    static readonly AutoRect VirtualScreen = new(-1920, -200, 1920, 1080);
    static readonly AutoRect Small = new(-50, -20, 50, 60);

    [Theory]
    [InlineData(500, 400, 516, 416)]
    [InlineData(950, 400, 734, 416)]
    [InlineData(500, 780, 516, 664)]
    [InlineData(990, 790, 774, 674)]
    [InlineData(0, 0, 16, 16)]
    [InlineData(999, 0, 783, 16)]
    [InlineData(0, 799, 16, 683)]
    public void CardRect_StaysOnTheMonitorAtEveryEdgeAndCorner(int x, int y, int left, int top)
    {
        Assert.Equal(
            AutoRect.FromXYWH(left, top, 200, 100),
            CaptureGeometry.CardRect(new AutoPoint(x, y), 200, 100, 16, Monitor)
        );
    }

    [Fact]
    public void CardRect_OnAMonitorLeftOfAndAboveThePrimary_KeepsItsNegativeCoordinates()
    {
        var monitor = new AutoRect(-1920, -200, 0, 880);
        Assert.Equal(
            AutoRect.FromXYWH(-226, 754, 200, 100),
            CaptureGeometry.CardRect(new AutoPoint(-10, 870), 200, 100, 16, monitor)
        );
    }

    [Fact]
    public void CardRect_WiderThanTheRoomOnEitherSide_IsHeldAgainstTheLeftEdge()
    {
        var monitor = new AutoRect(0, 0, 300, 800);
        Assert.Equal(
            AutoRect.FromXYWH(0, 416, 200, 100),
            CaptureGeometry.CardRect(new AutoPoint(150, 400), 200, 100, 16, monitor)
        );
    }

    [Theory]
    [InlineData(100, 100, 91, 91)]
    [InlineData(-1920, 0, -1920, -9)]
    [InlineData(1919, 500, 1901, 491)]
    [InlineData(-1920, -200, -1920, -200)]
    [InlineData(1919, 1079, 1901, 1061)]
    public void MagnifierSource_IsNineteenPixelsAroundTheCursor_ShiftedInsideTheScreen(int x, int y, int left, int top)
    {
        Assert.Equal(AutoRect.FromXYWH(left, top, 19, 19), CaptureGeometry.MagnifierSource(new AutoPoint(x, y), VirtualScreen));
    }

    [Theory]
    [InlineData(5, 7, 5, 7, 5, 7, 1, 1)]
    [InlineData(10, 10, 5, 7, 5, 7, 6, 4)]
    [InlineData(-3, -2, 2, 1, -3, -2, 6, 4)]
    public void Selection_IncludesThePressedAndTheReleasedPixel(
        int pressedX,
        int pressedY,
        int releasedX,
        int releasedY,
        int x,
        int y,
        int width,
        int height
    )
    {
        Assert.Equal(
            AutoRect.FromXYWH(x, y, width, height),
            CaptureGeometry.Selection(new AutoPoint(pressedX, pressedY), new AutoPoint(releasedX, releasedY))
        );
    }

    [Theory]
    [InlineData(0, 0, 1, 0, 1, 0)]
    [InlineData(-50, 0, -1, 0, -50, 0)]
    [InlineData(40, 50, 1, 1, 40, 50)]
    [InlineData(-50, -20, -1, -1, -50, -20)]
    public void Nudge_MovesByOnePixel_AndStaysInsideTheScreen(int x, int y, int dx, int dy, int left, int top)
    {
        Assert.Equal(AutoRect.FromXYWH(left, top, 10, 10), CaptureGeometry.Nudge(AutoRect.FromXYWH(x, y, 10, 10), dx, dy, Small));
    }

    [Theory]
    [InlineData(0, 0, 10, 10, 1, 0, 11, 10)]
    [InlineData(0, 0, 1, 1, -1, -1, 1, 1)]
    [InlineData(40, 50, 10, 10, 1, 1, 10, 10)]
    [InlineData(0, 0, 10, 10, 0, -1, 10, 9)]
    public void Resize_ChangesTheSize_NeverBelowOnePixelNorPastTheScreen(
        int x,
        int y,
        int width,
        int height,
        int dw,
        int dh,
        int newWidth,
        int newHeight
    )
    {
        Assert.Equal(
            AutoRect.FromXYWH(x, y, newWidth, newHeight),
            CaptureGeometry.Resize(AutoRect.FromXYWH(x, y, width, height), dw, dh, Small)
        );
    }

    [Fact]
    public void ClientAndScreenCoordinates_MapThroughANegativeOrigin()
    {
        Assert.Equal(new AutoPoint(-1920, -200), CaptureGeometry.ToScreen(new AutoPoint(0, 0), VirtualScreen));
        Assert.Equal(new AutoPoint(1930, 300), CaptureGeometry.ToClient(new AutoPoint(10, 100), VirtualScreen));
        Assert.Equal(AutoRect.FromXYWH(1920, 200, 5, 5), CaptureGeometry.ToClient(AutoRect.FromXYWH(0, 0, 5, 5), VirtualScreen));
    }

    [Fact]
    public void Union_BoundsBothRects_AndAnEmptyRectAddsNothing()
    {
        Assert.Equal(new AutoRect(0, 0, 30, 40), CaptureGeometry.Union(new AutoRect(0, 0, 10, 10), new AutoRect(20, 30, 30, 40)));
        Assert.Equal(new AutoRect(5, 5, 6, 6), CaptureGeometry.Union(AutoRect.Empty, new AutoRect(5, 5, 6, 6)));
        Assert.Equal(new AutoRect(5, 5, 6, 6), CaptureGeometry.Union(new AutoRect(5, 5, 6, 6), new AutoRect(9, 9, 9, 20)));
    }

    [Theory]
    [InlineData(152, 100, 1920, 6, 152)]
    [InlineData(152, 400, 1920, 6, 400)]
    [InlineData(152, 4000, 1920, 6, 1908)]
    [InlineData(152, 400, 120, 6, 152)]
    [InlineData(0, 400, 120, 6, 108)]
    public void CardContentWidth_FitsTheMonitor_ButHoldsTheWholeMagnifier(
        int side,
        int widest,
        int monitorWidth,
        int padding,
        int expected
    ) => Assert.Equal(expected, CaptureGeometry.CardContentWidth(side, widest, monitorWidth, padding));

    [Fact]
    public void Truncate_KeepsFortyCharacters()
    {
        var forty = new string('a', 40);
        Assert.Equal(forty, CaptureGeometry.Truncate(forty));
        Assert.Equal(forty + "…", CaptureGeometry.Truncate(forty + "b"));
    }

    [Fact]
    public void Hex_AndRectText_AreTheCardsFormats()
    {
        Assert.Equal("#123456", CaptureGeometry.Hex(0xFF123456));
        Assert.Equal("rect: -10, 20, 30 × 40", CaptureGeometry.RectText(AutoRect.FromXYWH(-10, 20, 30, 40)));
    }
}
