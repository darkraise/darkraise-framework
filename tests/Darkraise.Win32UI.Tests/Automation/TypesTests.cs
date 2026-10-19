using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Tests.Automation;

public class AutoPointTests
{
    [Fact]
    public void Constructor_SetsValues()
    {
        var p = new AutoPoint(10, 20);
        Assert.Equal(10, p.X);
        Assert.Equal(20, p.Y);
    }

    [Fact]
    public void Empty_IsDefault()
    {
        Assert.True(AutoPoint.Empty.IsEmpty);
        Assert.Equal(0, AutoPoint.Empty.X);
    }

    [Fact]
    public void Offset_ReturnsNewPoint()
    {
        var p = new AutoPoint(5, 10);
        var o = p.Offset(3, -2);
        Assert.Equal(8, o.X);
        Assert.Equal(8, o.Y);
    }

    [Fact]
    public void AddOperator()
    {
        var a = new AutoPoint(1, 2);
        var b = new AutoPoint(3, 4);
        var result = a + b;
        Assert.Equal(4, result.X);
        Assert.Equal(6, result.Y);
    }

    [Fact]
    public void SubtractOperator()
    {
        var a = new AutoPoint(5, 10);
        var b = new AutoPoint(3, 4);
        var result = a - b;
        Assert.Equal(2, result.X);
        Assert.Equal(6, result.Y);
    }

    [Fact]
    public void Equality()
    {
        var a = new AutoPoint(1, 2);
        var b = new AutoPoint(1, 2);
        Assert.Equal(a, b);
    }

    [Fact]
    public void ToString_Format()
    {
        var p = new AutoPoint(10, 20);
        Assert.Equal("(10, 20)", p.ToString());
    }
}

public class AutoRectTests
{
    [Fact]
    public void Constructor_SetsValues()
    {
        var r = new AutoRect(10, 20, 110, 70);
        Assert.Equal(10, r.Left);
        Assert.Equal(20, r.Top);
        Assert.Equal(110, r.Right);
        Assert.Equal(70, r.Bottom);
    }

    [Fact]
    public void WidthHeight()
    {
        var r = new AutoRect(10, 20, 110, 70);
        Assert.Equal(100, r.Width);
        Assert.Equal(50, r.Height);
    }

    [Fact]
    public void Center()
    {
        var r = new AutoRect(0, 0, 100, 50);
        Assert.Equal(new AutoPoint(50, 25), r.Center);
    }

    [Fact]
    public void FromXYWH()
    {
        var r = AutoRect.FromXYWH(10, 20, 100, 50);
        Assert.Equal(10, r.Left);
        Assert.Equal(20, r.Top);
        Assert.Equal(110, r.Right);
        Assert.Equal(70, r.Bottom);
    }

    [Fact]
    public void Contains_Point()
    {
        var r = new AutoRect(10, 20, 110, 70);
        Assert.True(r.Contains(50, 40));
        Assert.True(r.Contains(10, 20)); // inclusive start
        Assert.False(r.Contains(110, 70)); // exclusive end
        Assert.False(r.Contains(5, 40)); // outside
    }

    [Fact]
    public void IntersectsWith()
    {
        var a = new AutoRect(0, 0, 100, 100);
        var b = new AutoRect(50, 50, 150, 150);
        var c = new AutoRect(200, 200, 300, 300);
        Assert.True(a.IntersectsWith(b));
        Assert.False(a.IntersectsWith(c));
    }

    [Fact]
    public void Offset()
    {
        var r = new AutoRect(10, 20, 110, 70);
        var o = r.Offset(5, -5);
        Assert.Equal(15, o.Left);
        Assert.Equal(15, o.Top);
        Assert.Equal(115, o.Right);
        Assert.Equal(65, o.Bottom);
    }

    [Fact]
    public void Inflate()
    {
        var r = new AutoRect(10, 20, 110, 70);
        var i = r.Inflate(5, 5);
        Assert.Equal(5, i.Left);
        Assert.Equal(15, i.Top);
        Assert.Equal(115, i.Right);
        Assert.Equal(75, i.Bottom);
    }

    [Fact]
    public void IsEmpty()
    {
        Assert.True(AutoRect.Empty.IsEmpty);
        Assert.False(new AutoRect(0, 0, 1, 1).IsEmpty);
    }
}

public class CoordTests
{
    [Fact]
    public void Absolute_Resolve()
    {
        Coord c = 50;
        Assert.Equal(150, c.Resolve(100, 200));
    }

    [Fact]
    public void Center_Resolve()
    {
        var c = Coord.Center;
        Assert.Equal(200, c.Resolve(100, 200));
    }

    [Fact]
    public void Fraction_Resolve()
    {
        Coord c = 0.5;
        Assert.Equal(200, c.Resolve(100, 200));
    }

    [Fact]
    public void Fraction_Zero()
    {
        Coord c = 0.0;
        Assert.Equal(100, c.Resolve(100, 200));
    }

    [Fact]
    public void Fraction_One()
    {
        Coord c = 1.0;
        Assert.Equal(300, c.Resolve(100, 200));
    }

    [Fact]
    public void Reverse_Resolve()
    {
        var c = Coord.Reverse(20);
        Assert.Equal(280, c.Resolve(100, 200));
    }

    [Fact]
    public void ImplicitInt()
    {
        Coord c = 42;
        Assert.Equal(42, c.Resolve(0, 100));
    }

    [Fact]
    public void ImplicitDouble()
    {
        Coord c = 0.25;
        Assert.Equal(25, c.Resolve(0, 100));
    }

    [Fact]
    public void ToString_UnderAGermanCulture_WritesTheInvariantForms()
    {
        string fraction = "";
        string reverse = "";
        TestCulture.RunUnderGerman(() =>
        {
            fraction = Coord.Fraction(0.5).ToString();
            reverse = Coord.Reverse(12).ToString();
        });

        Assert.Equal("0.50f", fraction);
        Assert.Equal("-12", reverse);
    }
}
