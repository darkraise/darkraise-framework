using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

public sealed class PolygonSplitTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    [InlineData(-40)]
    [InlineData(90)]
    public void ThreeBoxesInARow_AreCutApart_AtAnyAngle(double degrees)
    {
        // Given out of order; the row runs from low to high along the axis that holds more of it.
        PolygonMesh row = Turned(Together(Box(3, .5f), Box(0, .3f), Box(6, .7f)), degrees);

        float[] sizes = [.. Enumerable.Range(0, 3).Select(part => Height(new SplitStep(3, part).Run(row)))];

        Assert.Equal([.6f, 1, 1.4f], sizes.Select(size => MathF.Round(size, 3)));
    }

    [Fact]
    public void ARowTheOtherWay_StillBeginsAtTheLowEnd()
    {
        PolygonMesh row = Turned(Together(Box(3, .5f), Box(0, .3f), Box(6, .7f)), 180);

        Assert.Equal(1.4f, Height(new SplitStep(3, 0).Run(row)), 1e-3f);
        Assert.Equal(.6f, Height(new SplitStep(3, 2).Run(row)), 1e-3f);
    }

    [Fact]
    public void APartOfSeveralPieces_StaysTogether_AndCrumbsGoToTheNearest()
    {
        // Two boxes on each other make the first part; a crumb of one triangle floats near the second.
        PolygonMesh crumb = Of([new(3.8f, 0, 0), new(3.9f, 0, 0), new(3.8f, .1f, 0)], [0, 1, 2]);
        PolygonMesh row = Together(Box(0, .5f), Box(.2f, .3f, 2), Box(4, .5f), crumb);

        PolygonMesh first = new SplitStep(2, 0).Run(row);
        PolygonMesh second = new SplitStep(2, 1).Run(row);

        Assert.Equal(2 * Box(0, 1).Sizes.Length, first.Sizes.Length);
        Assert.Equal(Box(0, 1).Sizes.Length + 1, second.Sizes.Length);
        Assert.Equal(row.Points.Length, first.Points.Length + second.Points.Length);
    }

    [Fact]
    public void PiecesThatOnlyLieClose_AreOnePiece_AndKeepTheirPoints()
    {
        // The same box, each face with points of its own, as a file with seams has it.
        PolygonMesh box = Box(0,  .5f);
        PolygonMesh torn = Of(
            [.. box.Corners.ToArray().Select(p => box.Points.Span[p])],
            [.. FacesOf(box).Select((face, f) => face.Select((_, i) => (f * 4) + i).ToArray())]
        );
        PolygonMesh row = Together(torn, Scaled(torn, 1, new Vector3(3, 0, 0)));

        PolygonMesh second = new SplitStep(2, 1).Run(row);

        Assert.Equal(torn.Sizes.Length, second.Sizes.Length);
        Assert.Equal(torn.Points.Length, second.Points.Length);
        Assert.Equal(2.5f, second.Points.ToArray().Min(p => p.X), 1e-5f);
    }

    [Fact]
    public void TooFewParts_AndPartsThatOverlap_AreRefused()
    {
        PolygonMesh two = Together(Box(0, .5f), Box(3, .5f));
        PolygonMesh overlapping = Together(Box(0, .5f), Box(.9f, .5f, 3));

        Assert.StartsWith("2 parts", Assert.Throws<MalformedFileException>(() => new SplitStep(3, 0).Run(two)).Message);
        Assert.Contains("overlap", Assert.Throws<MalformedFileException>(() => new SplitStep(2, 0).Run(overlapping)).Message);
        Assert.Throws<ArgumentOutOfRangeException>(() => new SplitStep(2, 2).Run(two));
        Assert.Throws<OperationCanceledException>(() =>
            new SplitStep(2, 0).Run(two, null, new CancellationToken(canceled: true))
        );
    }

    [Fact]
    public void AFile_NamesThePartItWants()
    {
        PolygonMeshFile file = Read(Triangle + """, "steps": [{ "do": "split", "parts": 3, "part": 2 }]""");

        Assert.Equal([new SplitStep(3, 2)], file.Steps);
        Assert.Equal([new SplitStep(3, 2)], Read(System.Text.Encoding.UTF8.GetString(Write(file))[1..^1]).Steps);
        MalformedFileException refused = Assert.Throws<MalformedFileException>(() =>
            Read(Triangle + """, "steps": [{ "do": "split", "parts": 3, "part": 3 }]""")
        );
        Assert.StartsWith("steps[0].part: ", refused.Message);
    }

    /// <summary>A box of 24 squares round a place on the X axis; more than a crumb.</summary>
    private static PolygonMesh Box(float x, float half, float z = 0)
    {
        PolygonMesh fine = new SoftenStep(1, []).Run(Cube());
        float reach = fine.Points.ToArray().Max(p => p.X);
        return Scaled(fine, half / reach, new Vector3(x, 0, z));
    }

    private static PolygonMesh Turned(PolygonMesh mesh, double degrees) => new TurnStep(degrees).Run(mesh);

    private static float Height(PolygonMesh mesh) => mesh.Points.ToArray().Max(p => p.Z) - mesh.Points.ToArray().Min(p => p.Z);
}
