using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>What each step does to the bones of a mesh and to the weights of its points.</summary>
public sealed class PolygonStepSkinTests
{
    // A step that is not here is one whose bones nobody has looked at.
    private static readonly Dictionary<Type, PolygonStep> Keeps = new()
    {
        [typeof(TurnStep)] = new TurnStep(90),
        [typeof(PlaceStep)] = new PlaceStep(4),
        [typeof(WeldStep)] = new WeldStep(0.001f),
        [typeof(SplitStep)] = new SplitStep(2, 0),
        [typeof(MendStep)] = new MendStep(0, 8, 0),
        [typeof(TurnOutStep)] = new TurnOutStep(),
        [typeof(UnwrapStep)] = new UnwrapStep(64),
        [typeof(KeepStep)] = new KeepStep("again"),
        [typeof(BakeStep)] = new BakeStep("source", 8),
        [typeof(ShadeStep)] = new ShadeStep(4, 1, 0),
        [typeof(EvenNormalsStep)] = new EvenNormalsStep(1, ["a"]),
        // Its edges stay, and with them its height.
        [typeof(SoftenStep)] = new SoftenStep(2, []) { Crease = new PolygonCreases(45, []) },
        // What these change is in PolygonBoneStepsTests.
        [typeof(BonesStep)] = new BonesStep([], 0, [], [], [], []),
        [typeof(PoseStep)] = new PoseStep([], [new PolygonTurn("foot", 'z', 90)]),
        [typeof(CutStep)] = new CutStep([new PolygonRect(0, 0, 0.5, 1)]),
        [typeof(SmoothStep)] = new SmoothStep(30, []),
        // The box is closed, so no face gets a twin.
        [typeof(BacksStep)] = new BacksStep(
            0.01f,
            8,
            2,
            [
                [],
                [new PolygonTurn("head", 'x', 20)],
            ]
        ),
        [typeof(MarkStep)] = new MarkStep("m") { Bones = ["head"] },
        [typeof(ReduceStep)] = new ReduceStep(36),
        // Without marks it leaves all as it is; what it makes of some is in SkeletonTests.
        [typeof(SkeletonStep)] = new SkeletonStep(new PolygonView("front"), []),
    };

    public static TheoryData<string> Names => [.. Keeps.Keys.Select(type => type.Name)];

    [Fact]
    public void EveryStepThereIs_IsNamedHere()
    {
        // One finds the weights anew and keeps none: BoneWeightsTests. Four leave the figure alone and give
        // it a clip, look at one or mend it: ClipStepTests, AnimateStepTests, ClipCheckTests, ClipGroundTests.
        string[] here =
        [
            .. Keeps
                .Keys.Select(type => type.Name)
                .Append(nameof(WeightsStep))
                .Append(nameof(ClipStep))
                .Append(nameof(CheckStep))
                .Append(nameof(GroundStep))
                .Append(nameof(AnimateStep))
                .Order(StringComparer.Ordinal),
        ];

        // What a mesh file can ask for: a step that it cannot is none.
        Assert.Equal(
            PolygonMeshFile
                .StepNames.Select(name => $"{char.ToUpperInvariant(name[0])}{name[1..]}Step")
                .Order(StringComparer.Ordinal),
            here
        );
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void AfterAStep_EachPointHasTheWeightsOfItsPlace_AndTheBonesStandWhereTheFigureStands(string name)
    {
        PolygonStep step = Keeps.Single(pair => pair.Key.Name == name).Value;
        PolygonMesh figure = step is SplitStep ? Row() : Figure();
        var work = new PolygonWork(figure);
        work.Do(new KeepStep("source"));

        work.Do(step);

        PolygonMesh after = work.Mesh;
        after.Check();
        PolygonSkin skin = after.Skin!;
        Assert.Equal(["foot", "head"], skin.Bones.Select(bone => bone.Name));
        Assert.Equal([-1, 0], skin.Bones.Select(bone => bone.Parent));
        // The bones stand on the middle of the floor and of the top, whatever was done to the figure.
        (Vector3 from, Vector3 to) = after.Bounds();
        Vector3 middle = (from + to) / 2;
        Near(middle with { Z = from.Z }, skin.Bones[0].Place);
        Near(middle with { Z = to.Z }, skin.Bones[1].Place);
        // As high as a point stands, so much it goes with the head.
        for (int point = 0; point < after.Points.Length; point++)
        {
            float height = (after.Points.Span[point].Z - from.Z) / (to.Z - from.Z);
            Assert.Equal(height, WeightOf(skin.Weights.Span[point], 1), 1e-5f);
            Assert.Equal(1 - height, WeightOf(skin.Weights.Span[point], 0), 1e-5f);
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void AfterAStep_TheMarkedFacesAreThoseAboveTheMiddleStill(string name)
    {
        PolygonStep step = Keeps.Single(pair => pair.Key.Name == name).Value;
        PolygonMesh figure = step is SplitStep ? Row() : Figure();
        // Two of five storeys and the top.
        figure = figure.With(marks: [new PolygonMark("high", Heights(figure).Select(z => z > 3).ToArray())]);
        var work = new PolygonWork(figure);
        work.Do(new KeepStep("source"));

        work.Do(step);

        PolygonMesh after = work.Mesh;
        (Vector3 from, Vector3 to) = after.Bounds();
        Assert.Equal(
            Heights(after).Select(z => (z - from.Z) / (to.Z - from.Z) > 0.6f),
            after.Marks.Single(mark => mark.Name == "high").Faces.ToArray()
        );

        static IEnumerable<float> Heights(PolygonMesh mesh) =>
            FacesOf(mesh).Select(face => face.Average(point => mesh.Points.Span[point].Z));
    }

    [Fact]
    public void ATurn_TurnsTheBonesToo()
    {
        PolygonMesh turned = new TurnStep(90).Run(Figure());

        Near(Vector3.UnitY, Vector3.Transform(Vector3.UnitX, turned.Skin!.Bones[0].Turn));
        // The head looked along Y already, and now looks back along X.
        Near(-Vector3.UnitX, Vector3.Transform(Vector3.UnitX, turned.Skin.Bones[1].Turn));
        PolygonMesh placed = new PlaceStep(4).Run(Figure());
        Assert.Equal(Figure().Skin!.Bones.Select(bone => bone.Turn), placed.Skin!.Bones.Select(bone => bone.Turn));
    }

    [Fact]
    public void ATurn_NeverPutsABoneFartherOutThanAFileMayHold()
    {
        PolygonMesh figure = Figure();
        PolygonMesh far = figure.With(skin: figure.Skin!.With(bone => bone with { Place = new Vector3(1e6f, 1e6f, 0) }));

        string said = Assert.Throws<ModelLimitExceededException>(() => new TurnStep(45).Run(far)).Message;

        Assert.Contains("farther out", said, StringComparison.Ordinal);
        new TurnStep(90).Run(far).Check();
        // The points too, or a bone that a later step finds from them would lie there.
        PolygonMesh corner = figure.With(points: figure.Points.ToArray().Select(p => new Vector3(1e6f, 1e6f, p.Z)).ToArray());
        Assert.Throws<ModelLimitExceededException>(() => new TurnStep(45).Run(corner));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWeld_GivesPointsOfOtherWeightsTheirMean(bool bare)
    {
        // Three points on one place: whole on the first bone, whole on the second, and half on each of the others.
        PolygonMesh mesh = Of(
            [
                new(0, 0, 0),
                new(1, 0, 0),
                new(1, 1, 0),
                new(0, 0, 0),
                new(1, 1, 0),
                new(0, 1, 0),
                new(0, 0, 0),
                new(0, 1, 0),
                new(-1, 0, 0),
            ],
            [0, 1, 2],
            [3, 4, 5],
            [6, 7, 8]
        );
        JointInfluences half = new(2, 3, 0, 0, new Vector4(.5f, .5f, 0, 0));
        JointInfluences[] weights = [Whole(0), Whole(0), Whole(1), Whole(1), Whole(1), default, half, Whole(3), Whole(3)];
        PolygonBone[] bones = [.. Enumerable.Range(0, 4).Select(i => new PolygonBone($"{i}", -1, default, Quaternion.Identity))];

        PolygonMesh welded = new WeldStep(0, bare).Run(mesh.With(skin: new PolygonSkin { Bones = bones, Weights = weights }));

        welded.Check();
        Assert.Equal(5, welded.Points.Length);
        ReadOnlySpan<JointInfluences> after = welded.Skin!.Weights.Span;
        Assert.Equal(1f / 3, WeightOf(after[0], 0), 1e-6f);
        Assert.Equal(1f / 3, WeightOf(after[0], 1), 1e-6f);
        Assert.Equal(1f / 6, WeightOf(after[0], 2), 1e-6f);
        Assert.Equal(1f / 6, WeightOf(after[0], 3), 1e-6f);
        Assert.Equal(Whole(1), after[2]);
        // One of the two has no weight at all, which says nothing about the other.
        Assert.Equal(Whole(3), after[3]);
    }

    [Fact]
    public void AMend_ThatPartsAPoint_GivesBothItsWeights()
    {
        // Two cubes that share one corner point only.
        PolygonMesh one = Cube();
        PolygonMesh both = Together(one, Scaled(one, 1, new Vector3(2, 2, 2)));
        PolygonMesh joined = new WeldStep(0).Run(both);
        Assert.Equal(15, joined.Points.Length);
        var bones = new[]
        {
            new PolygonBone("a", -1, default, Quaternion.Identity),
            new PolygonBone("b", 0, default, Quaternion.Identity),
        };
        JointInfluences[] weights = [.. joined.Points.ToArray().Select(at => at == Vector3.One ? Whole(1) : Whole(0))];

        PolygonMesh mended = new MendStep(0, 0, 0).Run(joined.With(skin: new PolygonSkin { Bones = bones, Weights = weights }));

        mended.Check();
        Assert.Equal(16, mended.Points.Length);
        Assert.Equal(
            mended.Points.ToArray().Select(at => at == Vector3.One ? 1 : 0),
            mended.Skin!.Weights.ToArray().Select(at => (int)at.Joint0)
        );
    }

    [Fact]
    public void AMend_OfAHundredThousandTrianglesOnOnePoint_IsNoWorkOfTheirSquare()
    {
        const int Count = 100_000;
        Vector3[] points = new Vector3[(2 * Count) + 1];
        int[][] faces = new int[Count][];
        for (int i = 0; i < Count; i++)
        {
            (points[(2 * i) + 1], points[(2 * i) + 2]) = (new Vector3(i + 1, 1, 0), new Vector3(i + 1, 1, 1));
            faces[i] = [0, (2 * i) + 1, (2 * i) + 2];
        }

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        Assert.Equal(Count, new MendStep(0, 32, 0).Run(Of(points, faces), cancellationToken: stop.Token).TriangleCount);
    }

    /// <summary>A box of five storeys, dressed and with normals, a foot below and a head above it that looks along Y.</summary>
    private static PolygonMesh Figure()
    {
        Vector3[] points =
        [
            .. Enumerable
                .Range(0, 24)
                .Select(i => new Vector3((i & 1) ^ ((i >> 1) & 1), (i >> 1) & 1, i / 4) + new Vector3(3, 5, 0)),
        ];
        int[][] walls =
        [
            .. Enumerable
                .Range(0, 20)
                .Select(i => (Low: i / 4 * 4, Side: i % 4))
                .Select(at =>
                    new[]
                    {
                        at.Low + at.Side,
                        at.Low + ((at.Side + 1) % 4),
                        at.Low + ((at.Side + 1) % 4) + 4,
                        at.Low + at.Side + 4,
                    }
                ),
        ];
        PolygonMesh box = Of(points, [.. walls, [3, 2, 1, 0], [20, 21, 22, 23]]);
        int corners = box.Corners.Length;
        // Each wall has a cell of a sheet of six by six, and floor and top the last two.
        Vector2[] uvs =
        [
            .. Enumerable
                .Range(0, corners)
                .Select(i => new Vector2((i / 4 % 4) + (((i + 1) >> 1) & 1), (i / 16) + ((i >> 1) & 1)) / 6),
        ];
        return box.With(
            uvs: [new("UVMap", uvs)],
            colours: [new("Shade", Enumerable.Repeat(Vector4.One, corners).ToArray())],
            skin: new PolygonSkin
            {
                Bones =
                [
                    new PolygonBone("foot", -1, new Vector3(3.5f, 5.5f, 0), Quaternion.Identity),
                    new PolygonBone(
                        "head",
                        0,
                        new Vector3(3.5f, 5.5f, 5),
                        Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2)
                    ),
                ],
                Weights = Array.ConvertAll(
                    points,
                    at => new JointInfluences(0, 1, 0, 0, new Vector4(1 - (at.Z / 5), at.Z / 5, 0, 0))
                ),
            }
        );
    }

    /// <summary>The figure, and beside it another one that no bone moves.</summary>
    private static PolygonMesh Row()
    {
        PolygonMesh figure = Figure();
        PolygonMesh row = Together(figure, Scaled(figure, 1, new Vector3(10, 0, 0)));
        JointInfluences[] weights = [.. figure.Skin!.Weights.Span, .. new JointInfluences[figure.Points.Length]];
        return row.With(skin: figure.Skin.With(weights));
    }

    private static JointInfluences Whole(ushort bone) => new(bone, 0, 0, 0, new Vector4(1, 0, 0, 0));

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"{expected} expected, {actual} is there");
}
