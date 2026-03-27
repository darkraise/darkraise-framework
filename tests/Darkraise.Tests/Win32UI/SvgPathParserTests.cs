namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;

public class SvgPathParserTests : IDisposable
{
    public SvgPathParserTests()
    {
        GdiPlusRenderer.Initialize();
    }

    public void Dispose()
    {
        GdiPlusRenderer.Shutdown();
    }

    private static IntPtr CreatePath()
    {
        NativeMethods.GdipCreatePath(0, out var path);
        return path;
    }

    private static void DeletePath(IntPtr path)
    {
        NativeMethods.GdipDeletePath(path);
    }

    [Fact]
    public void Parse_MoveTo_LineTo()
    {
        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, "M 10 10 L 20 20");
        DeletePath(path);
    }

    [Fact]
    public void Parse_RelativeCommands()
    {
        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, "m 10 10 l 10 10");
        DeletePath(path);
    }

    [Fact]
    public void Parse_HorizontalAndVerticalLines()
    {
        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, "M 5 5 H 20 V 20 h -15 v -15");
        DeletePath(path);
    }

    [Fact]
    public void Parse_CubicBezier()
    {
        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, "M 10 10 C 20 20 40 20 50 10");
        DeletePath(path);
    }

    [Fact]
    public void Parse_QuadraticBezier()
    {
        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, "M 10 10 Q 20 20 30 10");
        DeletePath(path);
    }

    [Fact]
    public void Parse_Arc()
    {
        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, "M 10 10 A 5 5 0 0 1 20 10");
        DeletePath(path);
    }

    [Fact]
    public void Parse_ArcWithLargeArcFlag()
    {
        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, "M 10 10 A 5 5 0 1 0 20 10");
        DeletePath(path);
    }

    [Fact]
    public void Parse_MultipleSubpaths()
    {
        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, "M 5 5 L 10 10 Z M 15 15 L 20 20 Z");
        DeletePath(path);
    }

    [Fact]
    public void Parse_ImplicitLineToAfterMove()
    {
        var path = CreatePath();
        // After M x y, subsequent coordinate pairs are treated as L
        SvgPathParser.ParseToGdiPath(path, "M 5 5 10 10 15 5");
        DeletePath(path);
    }

    [Fact]
    public void Parse_AdjacentNumbers_WithSignSeparator()
    {
        var path = CreatePath();
        // 10-5 means two numbers: 10 and -5
        SvgPathParser.ParseToGdiPath(path, "M10-5L20-10");
        DeletePath(path);
    }

    [Fact]
    public void Parse_AdjacentNumbers_WithDecimalSeparator()
    {
        var path = CreatePath();
        // 1.5.3 means two numbers: 1.5 and 0.3
        SvgPathParser.ParseToGdiPath(path, "M1.5.3L2.5.7");
        DeletePath(path);
    }

    [Fact]
    public void Parse_CommaSeparatedCoordinates()
    {
        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, "M5,5 L10,10 20,20");
        DeletePath(path);
    }

    [Fact]
    public void Parse_EmptyString_NoException()
    {
        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, "");
        DeletePath(path);
    }

    [Fact]
    public void Parse_NullString_NoException()
    {
        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, null!);
        DeletePath(path);
    }

    [Fact]
    public void Parse_SmoothCubicBezier()
    {
        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, "M 10 80 C 40 10 65 10 95 80 S 150 150 180 80");
        DeletePath(path);
    }

    [Fact]
    public void Parse_SmoothQuadraticBezier()
    {
        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, "M 10 80 Q 52.5 10 95 80 T 180 80");
        DeletePath(path);
    }

    [Fact]
    public void GetPathData_ReturnsNull_ForNone()
    {
        Assert.Null(IconData.GetPathData(IconKind.None));
    }

    [Fact]
    public void Parse_RealIcon_CheckCircle()
    {
        var data = IconData.GetPathData(IconKind.CheckCircle);
        Assert.NotNull(data);

        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, data);
        DeletePath(path);
    }

    [Theory]
    [InlineData(IconKind.Check)]
    [InlineData(IconKind.Heart)]
    [InlineData(IconKind.Settings)]
    [InlineData(IconKind.Home)]
    [InlineData(IconKind.Search)]
    [InlineData(IconKind.AlertCircle)]
    [InlineData(IconKind.ArrowRight)]
    [InlineData(IconKind.Star)]
    [InlineData(IconKind.User)]
    [InlineData(IconKind.Menu)]
    [InlineData(IconKind.LoaderCircle)]
    [InlineData(IconKind.Save)]
    [InlineData(IconKind.Trash2)]
    [InlineData(IconKind.Edit)]
    [InlineData(IconKind.X)]
    [InlineData(IconKind.Plus)]
    [InlineData(IconKind.Minus)]
    [InlineData(IconKind.ChevronDown)]
    [InlineData(IconKind.Info)]
    public void Parse_VariousIcons_NoException(IconKind kind)
    {
        var data = IconData.GetPathData(kind);
        Assert.NotNull(data);

        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, data);
        DeletePath(path);
    }

    [Theory]
    [InlineData(IconKind.Activity)]       // uses cubic bezier
    [InlineData(IconKind.Accessibility)]  // uses arc
    [InlineData(IconKind.Airplay)]        // uses Z (close path)
    [InlineData(IconKind.ALargeSmall)]    // uses multiple subpaths
    [InlineData(IconKind.AlarmClock)]     // uses circle arcs
    public void Parse_IconsWithComplexPaths_NoException(IconKind kind)
    {
        var data = IconData.GetPathData(kind);
        Assert.NotNull(data);

        var path = CreatePath();
        SvgPathParser.ParseToGdiPath(path, data);
        DeletePath(path);
    }
}
