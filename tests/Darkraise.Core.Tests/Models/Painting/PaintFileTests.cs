using Darkraise.Imaging;
using Darkraise.Tests.Models.Building;

namespace Darkraise.Tests.Models.Painting;

/// <summary>What is wrong in the paint of a part is told at its place.</summary>
public sealed class PaintFileTests
{
    private const string Tube = """ "name": "a", "shape": "tube", "path": [[0, 0, 100, 8], [0, 0, 160, 8]] """;
    private const string Melt =
        """ "name": "a", "shape": "melt", "pieces": [{ "shape": "tube", "path": [[0, 0, 100, 8], [0, 0, 160, 8]] }] """;

    [Theory]
    [InlineData(Tube, """{ "kind": "ramb", "colour": "red" }""", ".kind", "'ramp'")]
    [InlineData(Tube, """{ "colour": "red" }""", "", "'kind' is missing")]
    [InlineData(Tube, """{ "kind": "ramp" }""", "", "'colour' is missing")]
    [InlineData(Tube, """{ "kind": "ramp", "colour": "rad" }""", ".colour", "'red'")]
    [InlineData(Tube, """{ "kind": "ramp", "colour": "red", "row": {} }""", ".row", "'rows'")]
    [InlineData(Tube, """{ "kind": "ramp", "colour": "red", "by": 1.5 }""", ".by", "0 to 1")]
    [InlineData(Tube, """{ "kind": "ramp", "colour": "red", "between": [[0, 0, 1]] }""", ".between", "2 to 2")]
    [InlineData(Tube, """{ "kind": "ramp", "colour": "red", "between": [[0, 0, 1], [0, 0, 1]] }""", ".between[1]", "same")]
    [InlineData(Tube, """{ "kind": "spot", "colour": "red", "at": [0, 0, 1], "size": [0, 1, 1] }""", ".size[0]", "0.1 to")]
    [InlineData(Tube, """{ "kind": "table", "colours": {} }""", ".colours", "at least one line")]
    [InlineData(Tube, """{ "kind": "table", "colours": { "0": [] } }""", ".colours.0", "1 to")]
    [InlineData(Tube, """{ "kind": "table", "colours": { "2": ["red"] } }""", ".colours.2", "0 to 1")]
    [InlineData(Tube, """{ "kind": "table", "colours": { "0": ["red"], "0.0": ["red"] } }""", ".colours.0.0", "twice")]
    [InlineData(Tube, """{ "kind": "strands" }""", "", "'light' or 'dark'")]
    [InlineData(Tube, """{ "kind": "strands", "dark": "red", "count": 1 }""", ".count", "2 to")]
    [InlineData(Melt, """{ "kind": "strands", "dark": "red" }""", ".kind", "'line'")]
    [InlineData(Tube, """{ "kind": "strands", "dark": "red", "ragged": 0.5 }""", ".ragged", "'rows' or 'along'")]
    [InlineData(Melt, """{ "kind": "ramp", "colour": "red" }""", "", "'between'")]
    [InlineData(Melt, """{ "kind": "ramp", "colour": "red", "along": { "0": 1 } }""", ".along", "'between'")]
    [InlineData(Melt, """{ "kind": "ramp", "colour": "red", "across": { "0": 1 } }""", ".across", "'between'")]
    [InlineData(Melt, """{ "kind": "table", "colours": { "0": ["red"] } }""", ".kind", "'spot'")]
    [InlineData(Tube, """{ "kind": "line", "colour": "red", "points": [[0, 0, 1]] }""", ".points", "2 to 200")]
    [InlineData(Tube, """{ "kind": "line", "colour": "red", "points": [[0, 1], [0, 2]] }""", ".points[0]", "3 to 4")]
    [InlineData(Tube, """{ "kind": "line", "colour": "red", "points": [[0, 0, 1], [0, 0, 2, -1]] }""", ".points[1][3]", "0 to")]
    [InlineData(Tube, """{ "kind": "line", "colour": "red", "view": "front", "points": [[0, 1], [0, 2]] }""", ".view", "'views'")]
    public void AWrongLayer_IsNamedWithItsPlace(string part, string layer, string place, string says)
    {
        var error = Assert.Throws<MalformedFileException>(() =>
            Figures.Read(PaintedFigure.Text($$"""{ {{part}}, "paint": [{{layer}}] }"""))
        );

        Assert.StartsWith($"parts[0].paint[0]{place}: ", error.Message, StringComparison.Ordinal);
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"detail\": 0", "parts[0].detail: ")]
    [InlineData("\"rough\": 2", "parts[0].rough: ")]
    [InlineData("\"opacity\": 0", "parts[0].opacity: ")]
    [InlineData("\"paint\": {}", "parts[0].paint: ")]
    [InlineData("\"shade\": { \"wide\": [\"red\"] }", "parts[0].shade.wide: ")]
    [InlineData("\"shade\": { \"wide\": [\"red\", 2] }", "parts[0].shade.wide[1]: ")]
    [InlineData("\"shade\": { \"tight\": [\"rad\", 1] }", "parts[0].shade.tight[0]: ")]
    [InlineData("\"shade\": { \"tight\": [\"red\", 1, 0] }", "parts[0].shade.tight[2]: ")]
    [InlineData("\"shade\": { \"near\": [\"red\", 1] }", "parts[0].shade.near: ")]
    public void AWrongKeyOfAPart_IsNamedWithItsPlace(string key, string place)
    {
        var error = Assert.Throws<MalformedFileException>(() => Figures.Read(PaintedFigure.Text($$"""{ {{Tube}}, {{key}} }""")));

        Assert.StartsWith(place, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TooManyLayers_AreRefused()
    {
        string layers = string.Join(", ", Enumerable.Repeat("""{ "kind": "ramp", "colour": "red" }""", 65));

        var error = Assert.Throws<MalformedFileException>(() =>
            Figures.Read(PaintedFigure.Text($$"""{ {{Tube}}, "paint": [{{layers}}] }"""))
        );

        Assert.Equal("parts[0].paint: the list has 65 entries, allowed are 0 to 64", error.Message);
    }

    [Theory]
    [InlineData("\"detail\": 2", "detail")]
    [InlineData("\"shade\": {}", "shade")]
    [InlineData(
        """
            "paint": [{ "kind": "ramp", "colour": "#FF0000" }]
            """,
        "paint"
    )]
    public void PaintOnAPartOfAFileWithoutPaint_IsRefusedWithTheWayOut(string key, string name)
    {
        var error = Assert.Throws<MalformedFileException>(() => Figures.Read(Figures.File($$"""{ {{Tube}}, {{key}} }""")));

        Assert.StartsWith($"parts[0].{name}: ", error.Message, StringComparison.Ordinal);
        Assert.Contains("\"paint\": {}", error.Message, StringComparison.Ordinal);
    }
}
