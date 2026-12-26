using Darkraise.Css.Values;

namespace Darkraise.Tests.Css.Values;

[Trait("Category", "Webview")]
public sealed class CssImageTests
{
    [Fact]
    public void A_linear_gradient_points_down_unless_told_otherwise()
    {
        CssGradient down = Gradient("linear-gradient(red, blue)");
        Assert.Equal("180deg", down.Angle!.ToString());
        Assert.False(down.Repeating);

        CssGradient corner = Gradient("linear-gradient(to top left, red, blue)");
        Assert.Null(corner.Angle);
        Assert.Equal((-1, -1), (corner.SideX, corner.SideY));

        Assert.Equal("90deg", Gradient("linear-gradient(0.25turn, red, blue)").Angle!.ToString());
        Assert.Equal("0deg", Gradient("linear-gradient(0, red, blue)").Angle!.ToString());
    }

    [Fact]
    public void Stops_with_two_positions_are_two_stops_and_hints_have_no_colour()
    {
        CssGradient gradient = Gradient("repeating-linear-gradient(45deg, #000 0 10px, 30%, #fff 10px 20px)");
        Assert.True(gradient.Repeating);
        Assert.Equal(
            "rgb(0, 0, 0) 0px|rgb(0, 0, 0) 10px|30%|rgb(255, 255, 255) 10px|rgb(255, 255, 255) 20px",
            string.Join("|", gradient.Stops)
        );
        Assert.True(gradient.Stops[2].IsHint);
    }

    [Fact]
    public void A_radial_gradient_reads_its_shape_size_and_centre()
    {
        CssGradient ellipse = Gradient("radial-gradient(red, blue)");
        Assert.False(ellipse.Circle);
        Assert.Equal("farthest-corner", ellipse.SizeKeyword);
        Assert.Equal("50% 50%", ellipse.Position.ToString());

        CssGradient circle = Gradient("radial-gradient(circle 40px at right 10px top 5%, red, blue)");
        Assert.True(circle.Circle);
        Assert.Null(circle.SizeKeyword);
        Assert.Equal("40px", circle.RadiusX!.ToString());
        Assert.Equal("(100% + -10px) 5%", circle.Position.ToString());

        CssGradient sized = Gradient("radial-gradient(50px 30%, red, blue)");
        Assert.False(sized.Circle);
        Assert.Equal(("50px", "30%"), (sized.RadiusX!.ToString(), sized.RadiusY!.ToString()));
    }

    [Fact]
    public void A_conic_gradient_reads_its_start_and_centre_and_angle_stops()
    {
        CssGradient conic = Gradient("conic-gradient(from 0.5turn at 25% 75%, red 0deg 90deg, blue 50%)");
        Assert.Equal(CssGradientKind.Conic, conic.Kind);
        Assert.Equal("180deg", conic.Angle!.ToString());
        Assert.Equal("25% 75%", conic.Position.ToString());
        Assert.Equal("rgb(255, 0, 0) 0deg|rgb(255, 0, 0) 90deg|rgb(0, 0, 255) 50%", string.Join("|", conic.Stops));
    }

    [Theory]
    [InlineData("center", "50% 50%")]
    [InlineData("top", "50% 0%")]
    [InlineData("left 10px", "0% 10px")]
    [InlineData("top right", "100% 0%")]
    [InlineData("10px 20%", "10px 20%")]
    [InlineData("right 10px bottom 20%", "(100% + -10px) 80%")]
    [InlineData("bottom 5px left 0", "0px (100% + -5px)")]
    public void Positions_measure_from_the_top_left(string css, string expected)
    {
        CssParsedDeclaration parsed = CssDeclarationParser.Parse("object-position", CssDeclarationParser.Components(css));
        Assert.Equal(expected, parsed.Values[0].Value.ToString());
    }

    [Theory]
    [InlineData("10px left")]
    [InlineData("left right")]
    [InlineData("center 10px top")]
    [InlineData("left 10px top")]
    [InlineData("bottom 5px left")]
    public void Malformed_positions_do_not_parse(string css) =>
        Assert.Equal(
            CssDeclarationStatus.Invalid,
            CssDeclarationParser.Parse("object-position", CssDeclarationParser.Components(css)).Status
        );

    private static CssGradient Gradient(string css)
    {
        var reader = new CssValueReader(CssDeclarationParser.Components(css));
        CssGradient? gradient = CssGradients.Parse(reader);
        Assert.True(gradient is not null && reader.AtEnd, $"{css} did not parse");
        return gradient!;
    }
}
