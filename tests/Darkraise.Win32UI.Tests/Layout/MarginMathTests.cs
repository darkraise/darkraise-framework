namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Layout;

public class MarginMathTests
{
    private static readonly Margin Edges = new(1, 2, 3, 4);

    [Fact]
    public void Shrink_TakesEachAxisMarginOffTheOffer() =>
        Assert.Equal(new Size(96, 44), MarginMath.Shrink(new Size(100, 50), Edges));

    [Fact]
    public void Shrink_ClampsAtZero() =>
        Assert.Equal(new Size(0, 50), MarginMath.Shrink(new Size(100, 50), new Margin(60, 0, 60, 0)));

    [Fact]
    public void Shrink_LeavesAnUnboundedAxisUnbounded() =>
        Assert.Equal(new Size(int.MaxValue, 40), MarginMath.Shrink(new Size(int.MaxValue, 50), new Margin(5)));

    [Fact]
    public void Grow_AddsEachAxisMargin() => Assert.Equal(new Size(14, 26), MarginMath.Grow(new Size(10, 20), Edges));

    [Fact]
    public void Grow_SaturatesInsteadOfWrapping() =>
        Assert.Equal(new Size(int.MaxValue, 10), MarginMath.Grow(new Size(int.MaxValue, 0), new Margin(5)));

    [Fact]
    public void Deflate_MovesTheOriginAndShrinksTheSize() =>
        Assert.Equal(new Rectangle(11, 22, 96, 44), MarginMath.Deflate(new Rectangle(10, 20, 100, 50), Edges));

    [Fact]
    public void Deflate_ClampsAnOversizedMarginToAnEmptyBox() =>
        Assert.Equal(new Rectangle(90, 20, 0, 50), MarginMath.Deflate(new Rectangle(10, 20, 100, 50), new Margin(80, 0, 40, 0)));

    [Fact]
    public void Deflate_ByNothing_IsTheSlot() =>
        Assert.Equal(new Rectangle(10, 20, 100, 50), MarginMath.Deflate(new Rectangle(10, 20, 100, 50), Margin.Zero));

    [Theory]
    [InlineData(10, 5, 15)]
    [InlineData(int.MaxValue - 1, 5, int.MaxValue)]
    public void Add_Saturates(int extent, int inset, int expected) => Assert.Equal(expected, MarginMath.Add(extent, inset));
}
