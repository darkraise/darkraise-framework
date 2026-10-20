using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>Spec §7.7's readout: its formatting in the document's unit and where the plate sits.</summary>
public sealed class CanvasReadoutTests
{
    private static readonly SizeD Viewport = new(800, 600);
    private static readonly SizeD Plate = new(80, 40);

    [Fact]
    public void ThePlateSitsBelowAndRightOfTheCursorWhenThereIsRoom()
    {
        var at = ReadoutPlate.Place(new PointD(100, 100), Plate, Viewport);

        Assert.Equal(new PointD(100 + ReadoutPlate.CursorGap, 100 + ReadoutPlate.CursorGap), at);
    }

    [Fact]
    public void NearTheRightEdgeThePlateFlipsToTheLeftOfTheCursor()
    {
        var at = ReadoutPlate.Place(new PointD(780, 100), Plate, Viewport);

        Assert.Equal(780 - ReadoutPlate.CursorGap - Plate.Width, at.X);
        Assert.Equal(100 + ReadoutPlate.CursorGap, at.Y);
    }

    [Fact]
    public void NearTheBottomEdgeThePlateFlipsAboveTheCursor()
    {
        var at = ReadoutPlate.Place(new PointD(100, 590), Plate, Viewport);

        Assert.Equal(100 + ReadoutPlate.CursorGap, at.X);
        Assert.Equal(590 - ReadoutPlate.CursorGap - Plate.Height, at.Y);
    }

    [Fact]
    public void ThePlateStaysInsideTheViewportAndNeverCoversTheCursor()
    {
        for (int x = 0; x <= 800; x += 40)
        for (int y = 0; y <= 600; y += 40)
        {
            var cursor = new PointD(x, y);
            var at = ReadoutPlate.Place(cursor, Plate, Viewport);

            Assert.InRange(at.X, 0, Viewport.Width - Plate.Width);
            Assert.InRange(at.Y, 0, Viewport.Height - Plate.Height);
            bool covers =
                cursor.X >= at.X && cursor.X <= at.X + Plate.Width && cursor.Y >= at.Y && cursor.Y <= at.Y + Plate.Height;
            Assert.False(covers, $"the plate covers the cursor at {cursor}");
        }
    }

    [Theory]
    [InlineData(RulerUnit.Pixels, 72, 120.4, "120 px")]
    [InlineData(RulerUnit.Pixels, 72, -0.4, "0 px")]
    [InlineData(RulerUnit.Inches, 300, 450, "1.50 in")]
    [InlineData(RulerUnit.Centimeters, 254, 100, "1.00 cm")]
    [InlineData(RulerUnit.Inches, 0, 72, "1.00 in")]
    public void LengthsReadInTheDocumentsUnit(RulerUnit unit, double ppi, double documentPx, string expected) =>
        Assert.Equal(expected, new LengthUnits(unit, ppi).Format(documentPx));

    [Fact]
    public void ASizeReadoutHasAWidthRowAndAHeightRow()
    {
        var readout = CanvasReadout.ForSize(200, 100, new LengthUnits(RulerUnit.Pixels, 72));

        Assert.Equal(new[] { ("W", "200 px"), ("H", "100 px") }, readout.Rows);
    }

    [Fact]
    public void AnOffsetReadoutHasAnXRowAndAYRow()
    {
        var readout = CanvasReadout.ForOffset(15, -5, LengthUnits.Pixels);

        Assert.Equal(new[] { ("X", "15 px"), ("Y", "-5 px") }, readout.Rows);
    }

    [Fact]
    public void PercentagesAndAnglesFormatWithoutANegativeZero()
    {
        Assert.Equal("150.0%", CanvasReadout.FormatPercent(150, decimals: 1));
        Assert.Equal("75%", CanvasReadout.FormatPercent(75));
        Assert.Equal("0.0°", CanvasReadout.FormatDegrees(-0.01));
        Assert.Equal("-12.5°", CanvasReadout.FormatDegrees(-12.5));
    }

    [Fact]
    public void AContextWithoutUnitsReadsInPixels()
    {
        Assert.Equal(LengthUnits.Pixels, LengthUnits.Of(null));
        Assert.Equal(LengthUnits.Pixels, LengthUnits.Of(ToolContextTests.EmptyContext()));
    }

    [Fact]
    public void PaintingDrawsEveryLabelAndEveryValue()
    {
        var ctx = new RecordingDrawingContext();
        var readout = CanvasReadout.ForSize(200, 100, LengthUnits.Pixels);

        ReadoutPlate.Paint(ctx, readout, new PointD(100, 100), Viewport);

        Assert.Equal(new[] { "W", "200 px", "H", "100 px" }, ctx.Texts.Select(t => t.Value));
        Assert.All(
            ctx.Texts.Where(t => t.Value.EndsWith("px", StringComparison.Ordinal)),
            t => Assert.Equal(EditorMetrics.ReadoutText, t.Color)
        );
    }

    /// <summary>The recording context measures every text as empty, so the plate is its padding and column gap wide and
    /// two lines and its padding tall.</summary>
    [Theory]
    [InlineData(100, 100)]
    [InlineData(790, 590)]
    public void ThePlateIsFilledWhereItIsPlaced_AndItsRowsStackInsideIt(int cursorX, int cursorY)
    {
        var ctx = new RecordingDrawingContext();
        float width = ReadoutPlate.PadX * 2 + ReadoutPlate.ColumnGap;
        float height = ReadoutPlate.PadY * 2 + ReadoutPlate.LineHeight * 2;
        var at = ReadoutPlate.Place(new PointD(cursorX, cursorY), new SizeD(width, height), Viewport);
        float x = (float)at.X;
        float y = (float)at.Y;

        ReadoutPlate.Paint(ctx, CanvasReadout.ForSize(200, 100, LengthUnits.Pixels), new PointD(cursorX, cursorY), Viewport);

        Assert.Equal(
            new RecordingDrawingContext.RoundedFill(x, y, width, height, ReadoutPlate.Radius, EditorMetrics.ReadoutPlate),
            Assert.Single(ctx.RoundedFills)
        );
        float labelX = x + ReadoutPlate.PadX;
        float valueX = labelX + ReadoutPlate.ColumnGap;
        float firstRow = y + ReadoutPlate.PadY;
        float secondRow = firstRow + ReadoutPlate.LineHeight;
        Assert.Equal(
            [(labelX, firstRow), (valueX, firstRow), (labelX, secondRow), (valueX, secondRow)],
            ctx.Texts.Select(t => (t.X, t.Y))
        );
    }

    [Fact]
    public void AToolOffersNoReadoutUnlessItSaysSo()
    {
        IToolController tool = new HandToolController();

        Assert.Null(tool.Readout);
    }
}
