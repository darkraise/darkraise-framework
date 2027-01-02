using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Web;

namespace Darkraise.Tests.Layout.Text;

[Trait("Category", "Webview")]
public sealed class RunPlacesTests
{
    private static readonly float[] Advances = [99, 10, 0, 7.5f, 20, 99];

    private static readonly TextRunContext Backwards = new() { IsRightToLeft = true };

    private static TextRunItem Run(bool isRightToLeft) =>
        new(null, "abcd", default, 100, 0, Advances[1..5], default) { Context = isRightToLeft ? Backwards : null };

    [Theory]
    [InlineData(false, "100 110 110 117.5 137.5")]
    [InlineData(true, "137.5 127.5 127.5 120 100")]
    public void A_unit_becomes_an_x(bool isRightToLeft, string expected)
    {
        TextRunItem run = Run(isRightToLeft);
        var places = RunPlaces.Of(run);

        Assert.Equal(
            expected,
            string.Join(
                ' ',
                Enumerable.Range(0, 5).Select(unit => FormattableString.Invariant($"{places.StartOf(run.Advances, 0, unit)}"))
            )
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_x_becomes_its_unit_again(bool isRightToLeft)
    {
        TextRunItem run = Run(isRightToLeft);
        var places = RunPlaces.Of(run);

        foreach (int unit in (int[])[0, 1, 3, 4])
        {
            float x = places.StartOf(run.Advances, 0, unit);
            Assert.Equal(unit, TextSelection.UnitAt(run, x));
            Assert.Equal(x, places.Across(places.Across(x)));
        }
    }

    [Fact]
    public void A_part_keeps_its_left_edge_left_of_its_right_one()
    {
        Assert.Equal((110, 117.5f), RunPlaces.Of(Run(false)).Across(110, 117.5f));
        Assert.Equal((120, 127.5f), RunPlaces.Of(Run(true)).Across(110, 117.5f));
    }

    [Theory]
    [InlineData(0, 110)]
    [InlineData(1, 127.5f)]
    [InlineData(2, 110)]
    public void A_fragment_goes_by_its_level(byte level, float expected)
    {
        var fragment = new LineFragment(LineFragmentKind.Text, null!, 1, 5, default) { Level = level };

        Assert.Equal(expected, RunPlaces.Of(fragment, 100, Advances).StartOf(Advances, 1, 1));
    }

    // What adds up to no round number, far from the page's left edge.
    [Fact]
    public void The_end_of_a_long_run_is_exactly_its_left_edge()
    {
        float[] advances = [.. Enumerable.Range(0, 1000).Select(i => 7.1f + i % 13 / 3f)];
        var run = new TextRunItem(null, new string('a', 1000), default, 12345.678f, 0, advances, default) { Context = Backwards };

        Assert.Equal(run.X, RunPlaces.Of(run).StartOf(advances, 0, 1000));
    }

    [Fact]
    public void A_run_from_left_to_right_gives_back_the_same_number()
    {
        const float X = 0.1f + 0.2f;

        Assert.Equal(X, RunPlaces.Of(Run(false)).Across(X));
    }

    [Fact]
    public void Another_colour_keeps_the_context() =>
        Assert.Same(Backwards, Run(true).WithColor(new DisplayColor(1, 0, 0, 1)).Context);
}
