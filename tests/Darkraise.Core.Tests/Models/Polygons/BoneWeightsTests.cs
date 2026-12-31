using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>Weights found from where the bones lie in a mesh.</summary>
public sealed class BoneWeightsTests
{
    [Fact]
    public void ATubeOfTwoBones_PassesSmoothlyFromOneToTheOtherAtTheJoint()
    {
        PolygonMesh tube = Rig(
            TubeFigure.Tube(Vector3.Zero, new(0, 0, 2), 0.1f, 40),
            ("low", -1, Vector3.Zero),
            ("high", 0, new(0, 0, 1))
        );

        PolygonMesh done = Weighed(tube);

        // A ring is sixteen points, 0.05 above the one before.
        float[] high = [.. Enumerable.Range(0, 41).Select(ring => WeightOf(done.Skin!.Weights.Span[ring * 16], 1))];
        Assert.Equal(0, high.Take(14).Max());
        Assert.Equal(1, high.Skip(27).Min());
        Assert.Equal(0.5f, high[20], 0.02f);
        for (int ring = 1; ring < high.Length; ring++)
            Assert.InRange(high[ring] - high[ring - 1], 0, 0.4f);
        for (int point = 0; point < done.Points.Length; point++)
            Assert.Equal(high[point / 16], WeightOf(done.Skin!.Weights.Span[point], 1), 1e-3f);
    }

    [Fact]
    public void TwoLegsSideBySide_DoNotPullEachOther()
    {
        // Two millimetres apart, which is less than the room is measured in.
        PolygonMesh legs = Rig(
            Together(
                TubeFigure.Tube(new(0.101f, 0, 1), new(0.101f, 0, 0), 0.1f, 20),
                TubeFigure.Tube(new(-0.101f, 0, 1), new(-0.101f, 0, 0), 0.1f, 20)
            ),
            ("left", -1, new(0.101f, 0, 1)),
            ("left.end", 0, new(0.101f, 0, 0)),
            ("right", -1, new(-0.101f, 0, 1)),
            ("right.end", 2, new(-0.101f, 0, 0))
        );

        PolygonMesh done = Weighed(legs);

        for (int point = 0; point < done.Points.Length; point++)
        {
            JointInfluences at = done.Skin!.Weights.Span[point];
            bool left = done.Points.Span[point].X > 0;
            Assert.Equal(0, WeightOf(at, left ? 2 : 0) + WeightOf(at, left ? 3 : 1));
        }
    }

    [Fact]
    public void ASkirt_GoesWithTheHips_NotWithTheLegsInIt()
    {
        PolygonMesh body = TubeFigure.Tube(new(0, 0, 0.45f), new(0, 0, 1), 0.15f, 8);
        PolygonMesh skirt = Cone(0.75f, 0.15f, 0.2f, 0.4f);
        PolygonMesh doll = Rig(
            Together(
                skirt,
                body,
                TubeFigure.Tube(new(0.07f, 0, 0.47f), new(0.07f, 0, 0), 0.05f, 8),
                TubeFigure.Tube(new(-0.07f, 0, 0.47f), new(-0.07f, 0, 0), 0.05f, 8)
            ),
            ("hips", -1, new(0, 0, 0.55f)),
            ("chest", 0, new(0, 0, 0.8f)),
            ("left", 0, new(0.07f, 0, 0.45f)),
            ("right", 0, new(-0.07f, 0, 0.45f))
        );

        PolygonMesh done = Weighed(doll);

        for (int point = 0; point < skirt.Points.Length; point++)
        {
            JointInfluences at = done.Skin!.Weights.Span[point];
            Assert.True(WeightOf(at, 2) + WeightOf(at, 3) < 0.05f, $"{done.Points.Span[point]}: {at}");
        }

        int foot = Enumerable.Range(0, done.Points.Length).First(point => done.Points.Span[point] is { X: > 0, Z: < 0.01f });
        Assert.Equal(1, WeightOf(done.Skin!.Weights.Span[foot], 2), 1e-3f);
    }

    [Fact]
    public void PiecesThatHangTogetherWithNothing_HaveWeightsToo()
    {
        // Ten tubes one over the other with air between them, and a button that floats before them.
        PolygonMesh[] pieces =
        [
            .. Enumerable.Range(0, 10).Select(i => TubeFigure.Tube(new(0, 0, i * 0.2f), new(0, 0, (i * 0.2f) + 0.15f), 0.1f)),
            TubeFigure.Tube(new(0, -0.3f, 1.5f), new(0, -0.31f, 1.5f), 0.02f),
        ];
        PolygonMesh mesh = Rig(Together(pieces), ("low", -1, Vector3.Zero), ("high", 0, new(0, 0, 1)));

        PolygonMesh done = Weighed(mesh);

        Assert.Equal(1, WeightOf(done.Skin!.Weights.Span[0], 0));
        foreach (JointInfluences at in done.Skin.Weights.Span[^32..])
            Assert.Equal(1, WeightOf(at, 1));
    }

    [Fact]
    public void FacesWithoutAnArea_AndPointsWithoutAFace_AreNoHarm()
    {
        PolygonMesh tube = TubeFigure.Tube(Vector3.Zero, new(0, 0, 2), 0.1f, 10);
        PolygonMesh bad = Of(
            [.. tube.Points.Span, new(0, 0, 0.5f), new(3, 3, 1.9f), new(0, 0, 0.5f)],
            [.. FacesOf(tube), [0, 0, 1], [5, 21, 5], [176, 176, 176], [0, 16, 32], [176, 178, 0]]
        );

        PolygonMesh done = Weighed(Rig(bad, ("low", -1, Vector3.Zero), ("high", 0, new(0, 0, 1))));

        Assert.Equal(1, WeightOf(done.Skin!.Weights.Span[177], 1));
        Assert.Equal(done.Skin.Weights.Span[176], done.Skin.Weights.Span[178]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void APoint_GoesWithNoMoreBonesThanAsked(int most)
    {
        PolygonMesh figure = Figure();

        PolygonMesh done = Weighed(figure, most);

        int[] counts = [.. done.Skin!.Weights.ToArray().Select(at => Bones(at))];
        Assert.Equal(most, counts.Max());
    }

    [Fact]
    public void AWholeFigure_GoesWithTheBonesInItsLimbs()
    {
        TubeFigure figure = TubeFigure.Make(armsDown: true);

        PolygonMesh done = Weighed(new SkeletonStep(TubeFigure.Front, figure.Dots()).Run(figure.Mesh));

        PolygonSkin skin = done.Skin!;
        Assert.Equal(0, skin.Unweighted);
        // The points of the head, and of the feet, whose tubes lie wholly in one bone or two.
        for (int point = 0; point < done.Points.Length; point++)
        {
            Vector3 at = done.Points.Span[point];
            JointInfluences weights = skin.Weights.Span[point];
            if (at.Z > 1.9f)
                Assert.Equal(1, WeightOf(weights, skin.Number("Head")), 0.05f);
            if (at.Z < 0.05f)
            {
                string side = at.X > 0 ? "Left" : "Right";
                Assert.Equal(
                    1,
                    WeightOf(weights, skin.Number(side + "Foot")) + WeightOf(weights, skin.Number(side + "ToeBase")),
                    0.05f
                );
            }
        }
    }

    [Fact]
    public void OneThreadAndEight_FindTheSameToTheBit()
    {
        PolygonMesh figure = Figure();
        var step = new WeightsStep();

        PolygonMesh one = step.Run(figure, PolygonLimits.Default, new ParallelOptions { MaxDegreeOfParallelism = 1 });
        PolygonMesh eight = step.Run(figure, PolygonLimits.Default, new ParallelOptions { MaxDegreeOfParallelism = 8 });

        Assert.Equal(
            MemoryMarshal.AsBytes(one.Skin!.Weights.Span).ToArray(),
            MemoryMarshal.AsBytes(eight.Skin!.Weights.Span).ToArray()
        );
    }

    [Fact]
    public void AMeshWithoutBones_IsRefused_AndAStopIsHeard()
    {
        Assert.Contains(
            "the mesh has no bones",
            Assert.Throws<MalformedFileException>(() => new WeightsStep().Run(Cube())).Message,
            StringComparison.Ordinal
        );
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => new WeightsStep().Run(Figure(), null, stop.Token));
    }

    [Fact]
    public void ABoneVeryFarOut_CostsNoMoreThanOneBeside()
    {
        // A step for each half cube of its line would be some two thousand million of them.
        PolygonMesh small = Scaled(TubeFigure.Tube(new(0, 0, 0), new(0, 0, 1), 0.1f, 4), 1e-3f);
        PolygonMesh mesh = Rig(
            small,
            ("near", -1, new(0, 0, 0.0002f)),
            ("far", 0, new(0, 0, 1e6f)),
            ("aside", 0, new(9e5f, 0, 0))
        );

        PolygonMesh done = Weighed(mesh);

        Assert.All(done.Skin!.Weights.ToArray(), at => Assert.True(WeightOf(at, 0) + WeightOf(at, 1) + WeightOf(at, 2) > 0.999f));
    }

    [Fact]
    public void AFile_AsksForThem()
    {
        const string Bones = """ , "bones": [{ "name": "all", "place": [0,0,0] }], "steps": [{ "do": "weights", "bones": 2 }] """;

        PolygonMeshFile file = Read(Triangle + Bones);

        Assert.Equal(new WeightsStep(2), Assert.Single(PolygonMeshFile.Read(Write(file)).Steps));
        Assert.Equal(
            new WeightsStep(4),
            Assert.Single(Read(Triangle + Bones.Replace(", \"bones\": 2", "", StringComparison.Ordinal)).Steps)
        );
        foreach (
            (string text, string expected) in new[]
            {
                (Triangle + Bones.Replace("2 }]", "5 }]", StringComparison.Ordinal), "steps[0].bones"),
                (Triangle + """ , "steps": [{ "do": "weights" }] """, "steps[0]: the mesh has no bones"),
            }
        )
            Assert.Contains(expected, Assert.Throws<MalformedFileException>(() => Read(text)).Message, StringComparison.Ordinal);
    }

    private static PolygonMesh Figure()
    {
        TubeFigure figure = TubeFigure.Make();
        return new SkeletonStep(TubeFigure.Front, figure.Dots()).Run(figure.Mesh);
    }

    /// <summary>The step's result, with what holds for any: each point has weights that sum to 1.</summary>
    private static PolygonMesh Weighed(PolygonMesh mesh, int most = 4)
    {
        PolygonMesh done = new WeightsStep(most).Run(mesh);
        done.Check();
        foreach (JointInfluences at in done.Skin!.Weights.Span)
        {
            Assert.Equal(1, at.Weights.X + at.Weights.Y + at.Weights.Z + at.Weights.W, 1e-5f);
            Assert.True(Bones(at) <= most);
        }

        return done;
    }

    private static int Bones(JointInfluences at) =>
        (at.Weights.X > 0 ? 1 : 0) + (at.Weights.Y > 0 ? 1 : 0) + (at.Weights.Z > 0 ? 1 : 0) + (at.Weights.W > 0 ? 1 : 0);

    /// <summary>Bones that all look up.</summary>
    private static PolygonMesh Rig(PolygonMesh mesh, params (string Name, int Parent, Vector3 Place)[] bones) =>
        mesh.With(
            skin: new PolygonSkin
            {
                Bones =
                [
                    .. bones.Select(bone => new PolygonBone(
                        bone.Name,
                        bone.Parent,
                        bone.Place,
                        Quaternion.CreateFromAxisAngle(
                            Vector3.UnitX,
                            bone.Name is "left" or "right" ? -MathF.PI / 2 : MathF.PI / 2
                        )
                    )),
                ],
                Weights = new JointInfluences[mesh.Points.Length],
            }
        );

    /// <summary>A skirt without a floor, from its waist down.</summary>
    private static PolygonMesh Cone(float top, float narrow, float rim, float wide)
    {
        const int Rings = 8;
        PolygonMesh tube = TubeFigure.Tube(new(0, 0, top), new(0, 0, rim), 1, Rings);
        return Of(
            [
                .. tube
                    .Points.ToArray()
                    .Select(point =>
                    {
                        float radius = narrow + ((wide - narrow) * (top - point.Z) / (top - rim));
                        return new Vector3(point.X * radius, point.Y * radius, point.Z);
                    }),
            ],
            [.. FacesOf(tube).Where(face => face.Length == 4)]
        );
    }
}
