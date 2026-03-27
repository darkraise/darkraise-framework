using Darkraise.Win32UI.Layout;

namespace Darkraise.Tests.Win32UI;

public class MarginPaddingTests
{
    [Fact]
    public void Margin_UniformConstructor()
    {
        var m = new Margin(8);
        Assert.Equal(8, m.Left);
        Assert.Equal(8, m.Top);
        Assert.Equal(8, m.Right);
        Assert.Equal(8, m.Bottom);
        Assert.Equal(16, m.Horizontal);
        Assert.Equal(16, m.Vertical);
    }

    [Fact]
    public void Margin_HVConstructor()
    {
        var m = new Margin(4, 8);
        Assert.Equal(4, m.Left);
        Assert.Equal(8, m.Top);
        Assert.Equal(4, m.Right);
        Assert.Equal(8, m.Bottom);
        Assert.Equal(8, m.Horizontal);
        Assert.Equal(16, m.Vertical);
    }

    [Fact]
    public void Margin_FullConstructor()
    {
        var m = new Margin(1, 2, 3, 4);
        Assert.Equal(1, m.Left);
        Assert.Equal(2, m.Top);
        Assert.Equal(3, m.Right);
        Assert.Equal(4, m.Bottom);
        Assert.Equal(4, m.Horizontal);
        Assert.Equal(6, m.Vertical);
    }

    [Fact]
    public void Margin_Zero_AllZero()
    {
        var m = Margin.Zero;
        Assert.Equal(0, m.Left);
        Assert.Equal(0, m.Horizontal);
    }

    [Fact]
    public void Padding_UniformConstructor()
    {
        var p = new Padding(8);
        Assert.Equal(8, p.Left);
        Assert.Equal(8, p.Top);
        Assert.Equal(8, p.Right);
        Assert.Equal(8, p.Bottom);
        Assert.Equal(16, p.Horizontal);
        Assert.Equal(16, p.Vertical);
    }

    [Fact]
    public void Padding_HVConstructor()
    {
        var p = new Padding(4, 8);
        Assert.Equal(4, p.Left);
        Assert.Equal(8, p.Top);
        Assert.Equal(4, p.Right);
        Assert.Equal(8, p.Bottom);
    }

    [Fact]
    public void Padding_Zero_AllZero()
    {
        var p = Padding.Zero;
        Assert.Equal(0, p.Left);
        Assert.Equal(0, p.Horizontal);
    }

    [Fact]
    public void Margin_RecordEquality()
    {
        var a = new Margin(4, 8);
        var b = new Margin(4, 8);
        Assert.Equal(a, b);
    }

    [Fact]
    public void Padding_RecordEquality()
    {
        var a = new Padding(4, 8);
        var b = new Padding(4, 8);
        Assert.Equal(a, b);
    }
}
