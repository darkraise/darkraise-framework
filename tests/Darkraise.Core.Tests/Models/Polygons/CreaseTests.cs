using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>Edges that stay sharp, or a little so, when a mesh is rounded.</summary>
public sealed class CreaseTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ACubeWithAllEdgesCreased_StaysACube(int levels)
    {
        PolygonMesh soft = Creased(Cube(), levels, 1);

        Assert.Equal(6 * (int)Math.Pow(4, levels), soft.Sizes.Length);
        Assert.Equal(Cube().Points.ToArray(), soft.Points.ToArray()[..8]);
        foreach (Vector3 at in soft.Points.Span)
            Assert.Equal(1, MathF.Max(MathF.Abs(at.X), MathF.Max(MathF.Abs(at.Y), MathF.Abs(at.Z))), 1e-6f);
        foreach (int[] face in FacesOf(soft))
            Assert.Equal(
                1f / (1 << (2 * levels)) * 4,
                AreaOf(Of([.. face.Select(i => soft.Points.Span[i])], [0, 1, 2, 3])),
                1e-5
            );
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ASoftCrease_LiesBetweenNoneAndAWholeOne_TheSharperTheFarther(int levels)
    {
        float[] corner =
        [
            .. new[] { 0, 0.1, 0.25, 0.5, 0.7, 0.9, 0.99, 1 }.Select(c => Creased(Cube(), levels, c).Points.Span[7].X),
        ];

        Assert.Equal(0.5f, corner[0], 1e-6f);
        Assert.Equal(1, corner[^1]);
        for (int i = 1; i < corner.Length; i++)
            Assert.True(corner[i] > corner[i - 1] + 1e-4f, $"{i}: {corner[i]} after {corner[i - 1]}");
        // Whichever level the points are taken from, they lie on one surface.
        Assert.Equal(Creased(Cube(), 1, 0.25).Points.Span[7].X, corner[2], 1e-6f);
    }

    [Fact]
    public void ACreaseOfAQuarter_FollowsThePublishedRule()
    {
        // Its sharpness is 10 * 0.25^2 = 0.625, so on the first level a point where three meet stays by so much of itself.
        const double Left = 0.625;
        double corner = Left + ((1 - Left) * 5 / 9);
        double edge = (Left * 1) + ((1 - Left) * 0.75);
        // From there on all is smooth: (9v + 4 sum(e) + sum(f)) / 24, one end of each edge at 0 along its own way.
        double expected = ((9 * corner) + (4 * 2 * edge) + 1) / 24;

        PolygonMesh soft = Creased(Cube(), 1, 0.25);

        Assert.Equal(expected, soft.Points.Span[7].X, 1e-6);
        Assert.Equal(expected, -soft.Points.Span[0].Z, 1e-6);
    }

    [Fact]
    public void ACreaseThatEndsInASheet_LeavesItSmoothThere()
    {
        // A roof ridge that runs from the rim to the middle of a sheet and is flat from there on.
        PolygonMesh sheet = Grid(6, 6, (x, y) => x == 3 && y < 3 ? 1 : 0);
        PolygonMesh plain = Subdivision.Soften(sheet, new SoftenStep(1, []));

        PolygonMesh soft = Subdivision.Soften(sheet, new SoftenStep(1, []) { Crease = new PolygonCreases(60, []) });

        int At(int x, int y) => (y * 7) + x;
        // On the ridge the points slide along it: at its full height where it runs straight.
        Assert.Equal(1, soft.Points.Span[At(3, 1)].Z, 1e-6f);
        Assert.True(plain.Points.Span[At(3, 1)].Z < 0.8f);
        // Past its end the sheet is what it is without.
        Assert.True(Vector3.Distance(plain.Points.Span[At(3, 5)], soft.Points.Span[At(3, 5)]) < 1e-6f);
        // The flat borders beside it are no creases.
        Assert.True(Vector3.Distance(plain.Points.Span[At(0, 5)], soft.Points.Span[At(0, 5)]) < 1e-6f);
        Assert.All(soft.Points.ToArray(), at => Assert.InRange(at.Z, 0, 1.000001f));
    }

    [Fact]
    public void ACreaseThatMeetsARim_HoldsItsPointThere()
    {
        PolygonMesh roof = Grid(2, 3, (x, _) => x == 1 ? 1 : 0);

        PolygonMesh soft = Subdivision.Soften(roof, new SoftenStep(1, []) { Crease = new PolygonCreases(60, []) });

        Assert.Equal(new Vector3(1, 0, 1), soft.Points.Span[1]);
        Assert.Equal(new Vector3(1, 3, 1), soft.Points.Span[10]);
        Assert.Equal(1, soft.Points.Span[4].Z, 1e-6f);
    }

    [Theory]
    [InlineData(89.9, true)]
    [InlineData(90.1, false)]
    public void AnEdge_IsACreaseWhereItsFacesMeetAtMoreThanTheAngle(double angle, bool creased)
    {
        PolygonMesh soft = Subdivision.Soften(Cube(), new SoftenStep(1, []) { Crease = new PolygonCreases(angle, []) });

        Assert.Equal(creased ? 1 : 0.5f, soft.Points.Span[7].X, 1e-6f);
        // With no crease there every bit is as it is without the key.
        if (!creased)
            Assert.Equal(Subdivision.Soften(Cube(), new SoftenStep(1, [])).Points.ToArray(), soft.Points.ToArray());
    }

    [Fact]
    public void AMark_SoftensTheEdgesOnEitherSideOfItsFaces_AndTheSofterOfTwoCounts()
    {
        // The faces of the cube: below, above, before (-y), behind, left, right.
        PolygonMesh cube = Cube().With(marks: [Mark("low", 0), Mark("side", 4), Mark("all", 0, 1, 2, 3, 4, 5)]);

        Vector3[] low = Points(("low", 0));
        Vector3[] both = Points(("low", 0.5), ("side", 0));
        Vector3[] all = Points(("all", 0));

        // Above all three edges at the point stay sharp; below the one up the side alone does, which ends there.
        Assert.Equal(Vector3.One, low[7]);
        Assert.True(low[3].Z > -0.9f);
        Assert.True(both[6].X > -0.95f && both[7] == Vector3.One);
        Assert.Equal(Subdivision.Soften(Cube(), new SoftenStep(1, [])).Points.ToArray(), all);
        Assert.Contains("'none'", Assert.Throws<MalformedFileException>(() => Points(("none", 0))).Message);

        Vector3[] Points(params (string Mark, double Crease)[] soft) =>
            Subdivision
                .Soften(
                    cube,
                    new SoftenStep(1, [])
                    {
                        Crease = new PolygonCreases(60, [.. soft.Select(one => KeyValuePair.Create(one.Mark, one.Crease))]),
                    }
                )
                .Points.ToArray();

        static PolygonMark Mark(string name, params int[] faces) =>
            new(name, Enumerable.Range(0, 6).Select(faces.Contains).ToArray());
    }

    [Fact]
    public void UvBorders_StayAsTheyAre_AndUvsInsideAreMovedAsThePointsAre()
    {
        // A roof laid out flat, seen from above: its picture is its plan, so it has to stay that.
        PolygonMesh roof = Grid(4, 4, (x, _) => x == 1 ? 1 : 0);
        PolygonMesh dressed = With(
            roof,
            [.. roof.Corners.ToArray().Select(i => new Vector2(roof.Points.Span[i].X, roof.Points.Span[i].Y))]
        );

        PolygonMesh soft = Subdivision.Soften(dressed, new SoftenStep(1, []) { Crease = new PolygonCreases(60, []) });

        for (int corner = 0; corner < soft.Corners.Length; corner++)
        {
            Vector3 at = soft.Points.Span[soft.Corners.Span[corner]];
            Vector2 uv = soft.Uvs[0].Values.Span[corner];
            if (uv.X is > 0.01f and < 3.99f && uv.Y is > 0.01f and < 3.99f)
                Assert.True(Vector2.Distance(new Vector2(at.X, at.Y), uv) < 1e-5f, $"{at} has {uv}");
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void NewPoints_GoWithTheBonesAsThoseTheyLieBetween(int levels)
    {
        PolygonMesh strip = Grid(2, 1);
        PolygonBone[] bones = [.. Enumerable.Range(0, 6).Select(i => new PolygonBone($"{i}", -1, default, Quaternion.Identity))];
        JointInfluences[] weights =
        [
            .. Enumerable.Range(0, 6).Select(i => i == 5 ? default : new JointInfluences((ushort)i, 0, 0, 0, Vector4.UnitX)),
        ];

        PolygonMesh soft = Subdivision.Soften(
            strip.With(skin: new PolygonSkin { Bones = bones, Weights = weights }),
            new SoftenStep(levels, [])
        );

        soft.Check();
        ReadOnlySpan<JointInfluences> after = soft.Skin!.Weights.Span;
        Assert.Equal(weights, after[..6].ToArray());
        foreach (JointInfluences at in after[..5])
            Assert.Equal(1, at.Weights.X + at.Weights.Y + at.Weights.Z + at.Weights.W, 1e-6f);
        if (levels > 1)
            return;
        // The first square closes from 3 to 0; its middle has all four, that of the second only the three with a bone.
        Assert.Equal(new JointInfluences(0, 3, 0, 0, new Vector4(.5f, .5f, 0, 0)), after[6]);
        Assert.Equal(new JointInfluences(0, 1, 3, 4, new Vector4(.25f)), after[^2]);
        Assert.Equal(1f / 3, after[^1].Weights.X, 1e-6f);
        Assert.Equal(0, after[^1].Weights.W);
    }

    [Fact]
    public void TheKey_IsReadAndWritten_AndWhatIsWrongIsRefusedAtItsPlace()
    {
        const string Marked = """{ "do": "mark", "as": "round", "materials": ["green"] }""";
        PolygonMeshFile file = Read(
            $$"""{{Leaf}}, "steps": [{{Marked}}, { "do": "soften", "crease": { "angle": 55, "soft": { "round": 0.25, "no_strip": 1 } } }]"""
        );

        PolygonCreases crease = Assert.IsType<SoftenStep>(PolygonMeshFile.Read(Write(file)).Steps[1]).Crease!;

        Assert.Equal(55, crease.Angle);
        Assert.Equal([KeyValuePair.Create("round", 0.25), KeyValuePair.Create("no_strip", 1.0)], crease.Soft);
        Refused("""{ "soft": {} }""", "steps[0].crease: 'angle' is missing");
        Refused("""{ "angle": 181 }""", "steps[0].crease.angle: ");
        Refused(
            """{ "angle": 1, "soft": { "no_strap": 0 } }""",
            "steps[0].crease.soft.no_strap: no faces are marked so; the nearest is 'no_strip'"
        );
        Refused("""{ "angle": 1, "soft": { "no_strip": 2 } }""", "steps[0].crease.soft.no_strip: ");

        static void Refused(string crease, string said) =>
            Assert.StartsWith(
                said,
                Assert
                    .Throws<MalformedFileException>(() =>
                        Read($$"""{{Leaf}}, "steps": [{ "do": "soften", "crease": {{crease}} }]""")
                    )
                    .Message
            );
    }

    private static PolygonMesh Creased(PolygonMesh cube, int levels, double crease)
    {
        PolygonMesh marked = cube.With(marks: [new PolygonMark("all", Enumerable.Repeat(true, 6).ToArray())]);
        var creases = new PolygonCreases(60, [KeyValuePair.Create("all", crease)]);
        return Subdivision.Soften(marked, new SoftenStep(levels, []) { Crease = creases });
    }
}
