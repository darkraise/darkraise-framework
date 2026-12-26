using Darkraise.Models.Building;

namespace Darkraise.Tests.Models.Painting;

/// <summary>How much of a figure's paint is copied, on two parts that are alike, so that the shares are known.</summary>
public sealed class PaintShareTests
{
    private const string Tube = """ "shape": "tube", "path": [[0, 0, 100, 8], [0, 0, 160, 8]] """;
    private const string Copied = """{ "kind": "table", "colours": { "0": ["#FF0000"] } }""";

    [Theory]
    [InlineData("", 0)]
    [InlineData(Copied, 50)]
    [InlineData("""{ "kind": "table", "by": 0.5, "colours": { "0": ["#FF0000"] } }""", 25)]
    [InlineData(Copied + """, { "kind": "ramp", "colour": "#00FF00", "rows": { "0": 1 } }""", 0)]
    [InlineData(Copied + """, { "kind": "ramp", "colour": "#00FF00", "rows": { "0": 0.5 } }""", 25)]
    public void TheShareOfCopiedPaint_CountsWhatShowsOfIt(string layers, double percent)
    {
        foreach (string detail in new[] { "1", "2.5" })
        {
            PaintedFigure figure = PaintedFigure.Of(
                $$"""{ "name": "a", "detail": {{detail}}, "paint": [{{layers}}], {{Tube}} }""",
                $$"""{ "name": "b", {{Tube}} }"""
            );

            Assert.InRange(figure.Figure.Sheet!.CopiedShare * 100, percent - 0.6, percent + 0.6);
        }
    }

    [Fact]
    public void TrianglesTooSmallForATexel_CountAsCopiedToo()
    {
        const string Loft = """ "shape": "loft", "rows": { "100": [-10, 10, -10, 10], "180": [-10, 10, -10, 10] } """;
        PaintedFigure figure = PaintedFigure.Of(
            $$"""{ "name": "a", "columns": 128, "steps": 140, "detail": 0.1, "paint": [{{Copied}}], {{Loft}} }""",
            $$"""{ "name": "b", {{Loft}} }"""
        );

        Assert.InRange(figure.Figure.Sheet!.CopiedShare * 100, 49, 51);
    }

    [Fact]
    public void TheNumbersOfPaint_AreCountedApartFromThoseOfTheShapes()
    {
        PaintedFigure figure = PaintedFigure.Of(
            $$"""{ "name": "a", "detail": 2, "rough": 0.5, "paint": [{ "kind": "ramp", "colour": "#FF0000", "rows": { "110": 0, "150": 1 } }], {{Tube}} }"""
        );

        // The sheet's side, detail, rough, and two rows with their strengths; then the path and the two of the scale.
        Assert.Equal((7, 11), (figure.Figure.PaintNumbers, figure.Figure.Numbers));
        Assert.Equal(8, Assert.Single(figure.Figure.Parts).Numbers);
        Assert.Equal(1_000, FigureBars.Default.PaintRigNumbers);
        Assert.Equal(5, FigureBars.Default.CopiedPercent);
    }
}
