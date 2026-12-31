using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Polygons;
using Darkraise.Models.Rendering;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

public sealed class PolygonViewTests : IDisposable
{
    private const string Sheet = $$"""{{Triangle}}, "uvs": [{ "name": "m", "values": [0,0, 1,0, 1,1] }]""";

    private readonly string _folder = Directory.CreateTempSubdirectory("polygon-view-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(0, 0, 0, -1, 0)]
    [InlineData(90, 0, 1, 0, 0)]
    [InlineData(180, 0, 0, 1, 0)]
    [InlineData(0, 90, 0, 0, 1)]
    [InlineData(45, 30, 0.6123724f, -0.6123724f, 0.5f)]
    public void TheViewerStandsWhereTurnAndUpSay(double turn, double up, float x, float y, float z)
    {
        // A box whose middle is not the origin.
        PolygonMesh box = Scaled(Cube(), 1, new Vector3(3, 4, 5));

        ModelCamera camera = new PolygonView("a") { Turn = turn, Up = up }.CameraOf(box);

        // The model has Y up: z is up there and y comes towards the viewer.
        Vector3 towards = Vector3.Normalize(camera.Position - camera.Target);
        Assert.True(Vector3.Distance(new Vector3(x, z, -y), towards) < 1e-5f, $"{towards}");
        Assert.Equal(new Vector3(3, 5, -4), camera.Target);
        Assert.True(MathF.Abs(Vector3.Dot(towards, camera.Up)) < 1e-5f);
    }

    [Fact]
    public void BothWaysToFit_FillThePicture()
    {
        // Wide 2, deep 8, high 4.
        PolygonMesh box = Of([.. Cube().Points.ToArray().Select(p => p * new Vector3(1, 4, 2))], FacesOf(Cube()));
        var front = new PolygonView("a")
        {
            Parallel = true,
            Fit = PolygonFit.Front,
            Room = 1.5,
        };

        Assert.Equal(6, front.CameraOf(box).ParallelHeight!.Value, 1e-5f);
        Assert.Equal(
            MathF.Sqrt(4 + 64 + 16) * 1.5f,
            (front with { Fit = PolygonFit.Sphere }).CameraOf(box).ParallelHeight!.Value,
            1e-5f
        );
        // In perspective the near face, 4 high and 4 before the middle, takes 1 of 1.5 of the picture.
        ModelCamera near = (front with { Parallel = false }).CameraOf(box);
        Matrix4x4 toPicture = near.View * near.Projection(1);
        Vector4 top = Vector4.Transform(new Vector4(0, 2, 4, 1), toPicture);
        Assert.Equal(1 / 1.5f, top.Y / top.W, 1e-4f);
        Assert.InRange(top.Z / top.W, 0, 1);
    }

    [Fact]
    public void AFileWithViews_IsReadAndWritten()
    {
        const string Views = """
            "views": [{ "name": "front34", "turn": 45, "up": 25, "size": 256, "light": "flat", "parallel": true, "ground": "clear",
              "fit": "front", "room": 1.15 }, { "name": "b" }]
            """;

        PolygonMeshFile file = Read($"{Triangle}, {Views}");

        PolygonView[] expected =
        [
            new("front34")
            {
                Turn = 45,
                Up = 25,
                Size = 256,
                Flat = true,
                Parallel = true,
                Clear = true,
                Fit = PolygonFit.Front,
                Room = 1.15,
            },
            new("b"),
        ];
        Assert.Equal(expected, file.Views);
        Assert.Equal(expected, PolygonMeshFile.Read(Write(file)).Views);
    }

    [Fact]
    public void AView_IsFilledByWhatGoesWithItsBones_AsItLiesInThePose()
    {
        PolygonMesh arm = Arm();
        var view = new PolygonView("a")
        {
            Parallel = true,
            Fit = PolygonFit.Front,
            Room = 1,
            On = ["hand"],
        };

        // The hand is a cube of 2 round 5, 0, 0, and the finger that hangs on it one round 8, 0, 0.
        ModelCamera rest = view.CameraOf(arm);
        ModelCamera up = (view with { Pose = [new PolygonTurn("arm", 'y', -90)] }).CameraOf(arm);
        ModelCamera finger = (view with { On = ["finger"] }).CameraOf(arm);

        Near(new Vector3(6.5f, 0, 0), rest.Target);
        Assert.Equal(5, rest.ParallelHeight!.Value, 1e-4f);
        // Turned up about the shoulder: what was at x is at z, which is Y of a model.
        Near(new Vector3(0, 6.5f, 0), up.Target);
        Assert.Equal(5, up.ParallelHeight!.Value, 1e-4f);
        Near(new Vector3(8, 0, 0), finger.Target);
        Assert.Equal(2, finger.ParallelHeight!.Value, 1e-4f);
        // The rest of the arm is not cut off, though it lies far outside of what fills the picture.
        ModelCamera along = (view with { On = ["finger"], Turn = -90 }).CameraOf(arm);
        (float near, float far) = (along.Position.X + along.Near, along.Position.X + along.Far);
        Assert.True(near <= -1 && far >= 9, $"seen from {near} to {far}");
        Assert.Throws<MalformedFileException>(() => (view with { On = ["root"] }).CameraOf(Arm(root: true)));
        Assert.Throws<MalformedFileException>(() => view.CameraOf(Cube()));
    }

    [Fact]
    public void ABox_IsThatPartOfTheMeshAtRest_WithAndWithoutBones()
    {
        // From 1, 1, 1 to 5, 3, 9.
        PolygonMesh box = Of(
            [.. Cube().Points.ToArray().Select(p => (p * new Vector3(2, 1, 4)) + new Vector3(3, 2, 5))],
            FacesOf(Cube())
        );
        var view = new PolygonView("a")
        {
            Parallel = true,
            Fit = PolygonFit.Front,
            Room = 1,
            Box = new PolygonBox(new Vector3(0, 0, 0.75f), new Vector3(0.5f, 1, 1)),
        };

        ModelCamera camera = view.CameraOf(box);
        var posed = view with { Pose = [new PolygonTurn("arm", 'y', -90)] };

        Near(new Vector3(2, 8, -2), camera.Target);
        Assert.Equal(2, camera.ParallelHeight!.Value, 1e-5f);
        Assert.Equal(view.CameraOf(Arm()).Target, posed.CameraOf(Arm()).Target);
        Assert.Equal(view.CameraOf(Arm()).ParallelHeight, posed.CameraOf(Arm()).ParallelHeight);
    }

    [Fact]
    public void APosedView_ShowsThePosedMesh_AndLeavesTheMeshAlone()
    {
        PolygonMesh arm = Arm();
        Vector3[] before = arm.Points.ToArray();
        var view = new PolygonView("a") { Pose = [new PolygonTurn("hand", 'x', 0) { About = new Vector3(0, 0, 3) }] };
        view = view with { Pose = [view.Pose[0] with { Degrees = 90 }] };

        PolygonMesh posed = view.Posed(arm);

        Assert.Equal(before, arm.Points.ToArray());
        // About the up axis through the wrist at 4, 0, 0, the finger's middle goes from 8, 0, 0 to 4, 4, 0.
        Near(new Vector3(4, 4, 0), posed.Points.ToArray()[16..24].Aggregate(Vector3.Add) / 8);
        Assert.Same(arm, new PolygonView("b").Posed(arm));
        Assert.All(view.ModelOf(arm).Materials, material => Assert.True(material.DoubleSided));
        Assert.All((view with { Backs = false }).ModelOf(arm).Materials, material => Assert.False(material.DoubleSided));
        Assert.True(view.ShowsTheSameAs(new PolygonView("c") { Turn = 9, Pose = [view.Pose[0]] }));
        Assert.False(view.ShowsTheSameAs(new PolygonView("c")));
        Assert.False(view.ShowsTheSameAs(view with { Backs = false }));
    }

    [Fact]
    public void PosesAndBoxes_AreReadAndWritten()
    {
        const string Views = """
            "views": [{ "name": "a", "pose": { "hip": ["x", 60], "leg": [[0, 0.6, 0.8], -20] }, "backs": false, "bones": true, "on": ["leg"] },
              { "name": "b", "box": [[0, 0, 0.8], [1, 1.5, 1]] }]
            """;

        PolygonMeshFile file = Read($"{Leaf}, {Bones}, {Views}");
        PolygonMeshFile again = PolygonMeshFile.Read(Write(file));

        Assert.Equal(Write(file), Write(again));
        foreach (IReadOnlyList<PolygonView> views in new[] { file.Views, again.Views })
        {
            Assert.Equal(
                [new PolygonTurn("hip", 'x', 60), new PolygonTurn("leg", 'z', -20) { About = new Vector3(0, 0.6f, 0.8f) }],
                views[0].Pose
            );
            Assert.Equal((false, "leg"), (views[0].Backs, Assert.Single(views[0].On)));
            Assert.Null(views[0].Box);
            Assert.Equal(new PolygonBox(new Vector3(0, 0, 0.8f), new Vector3(1, 1.5f, 1)), views[1].Box);
            Assert.True(views[1].Backs);
            Assert.Equal((true, false), (views[0].Bones, views[1].Bones));
        }
    }

    [Theory]
    [InlineData("""{ "name": "a", "pose": { "hop": ["x", 60] } }""", "views[0].pose.hop: there is no bone")]
    [InlineData("""{ "name": "a", "pose": { "hip": ["w", 60] } }""", "views[0].pose.hip[0]: ")]
    [InlineData("""{ "name": "a", "pose": { "hip": [[0, 0, 0], 60] } }""", "views[0].pose.hip[0]: 0, 0, 0")]
    [InlineData("""{ "name": "a", "on": ["hop"] }""", "views[0].on[0]: there is no bone")]
    [InlineData("""{ "name": "a", "on": ["hip"], "box": [[0, 0, 0], [1, 1, 1]] }""", "views[0].on: ")]
    [InlineData("""{ "name": "a", "box": [[0, 0, 1], [1, 1, 0]] }""", "views[0].box[1]: ")]
    [InlineData("""{ "name": "a", "box": [[0, 0, 0], [0, 0, 0]] }""", "views[0].box[1]: ")]
    [InlineData("""{ "name": "a", "box": [[0, 0, 0], [0, 0, 3]] }""", "views[0].box[1][2]: ")]
    public void AWrongPoseOrFrame_IsRefusedAtItsPlace(string view, string said)
    {
        string file = $"{Leaf}, {Bones}, \"views\": [{view}]";

        Assert.StartsWith(said, Assert.ThrowsAny<FileFormatException>(() => Read(file)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMeshWithoutBones_TakesNoPose_AndPosesAreCountedWithThoseOfTheSteps()
    {
        const string Posed = """{ "name": "a", "pose": { "hip": ["x", 60] } }""";
        string many = string.Join(',', Enumerable.Repeat("{}", 64));

        Assert.Equal(
            "views[0].pose: the mesh has no bones",
            Assert.ThrowsAny<FileFormatException>(() => Read($"{Leaf}, \"views\": [{Posed}]")).Message
        );
        Assert.StartsWith(
            "views[0].pose: allowed are 64 poses",
            Assert
                .Throws<ModelLimitExceededException>(() =>
                    Read(
                        $$"""{{Leaf}}, {{Bones}}, "steps": [{ "do": "backs", "offset": 1, "poses": [{{many}}] }], "views": [{{Posed}}]"""
                    )
                )
                .Message
        );
    }

    [Theory]
    [InlineData("""{ "name": "a/b" }""", "views[0].name")]
    [InlineData("""{ "name": "" }""", "views[0].name")]
    [InlineData("""{ "name": "a" }, { "name": "A" }""", "views[1]")]
    [InlineData("""{ "name": "a", "up": 91 }""", "views[0].up")]
    [InlineData("""{ "name": "a", "light": "dim" }""", "views[0].light: \"lit\" or \"flat\"")]
    [InlineData("""{ "name": "a", "fit": "box" }""", "views[0].fit")]
    [InlineData("""{ "name": "a", "size": 9000 }""", "views[0].size")]
    [InlineData("""{ "name": "a", "room": 0.5 }""", "views[0].room")]
    [InlineData("""{ "name": "a", "trun": 1 }""", "'turn'")]
    public void AWrongView_IsRefusedAtItsPlace(string views, string said)
    {
        string file = $$"""{{Triangle}}, "views": [{{views}}]""";

        Assert.Contains(said, Assert.ThrowsAny<FileFormatException>(() => Read(file)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AViewWithoutASize_IsHeldToTheLimitToo()
    {
        const string Members = $$"""{{Triangle}}, "views": [{ "name": "a" }]""";

        Assert.Equal(512, ReadHere(Members, new PolygonLimits { MaxTexels = 512 }).Views[0].Size);
        Assert.Contains(
            "views[0]: ",
            Assert.ThrowsAny<FileFormatException>(() => ReadHere(Members, new PolygonLimits { MaxTexels = 511 })).Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Pictures_DressAMeshThatNamesNone()
    {
        byte[] colour = SurfaceBakeTests.Picture(1, 2, 3);
        byte[] normals = SurfaceBakeTests.Picture(128, 128, 255);
        File.WriteAllBytes(In("a.png"), colour);
        File.WriteAllBytes(In("b.png"), normals);

        PolygonMeshFile file = ReadHere($$"""{{Sheet}}, "pictures": { "colour": "a.png", "normals": "./b.png" }""");

        PolygonMaterial material = Assert.Single(file.Mesh.Materials);
        Assert.Equal(colour, material.ColourPicture!.Data.ToArray());
        Assert.Equal(normals, material.NormalPicture!.Data.ToArray());
        Assert.Equal(Vector3.One, material.Colour);
        Assert.Equal([In("a.png"), In("b.png")], file.FilesRead);
    }

    [Fact]
    public void WrongPictures_AreRefusedAtTheirPlace()
    {
        File.WriteAllBytes(In("a.png"), [1, 2]);

        Refuses($$"""{{Sheet}}, "pictures": { "colour": "gone.png" }""", "pictures.colour: gone.png");
        Refuses($$"""{{Sheet}}, "pictures": { "colour": "a.png" }""", "pictures.colour: a.png cannot be read as a picture");
        Refuses($$"""{{Sheet}}, "pictures": { "colour": "//host/share/a.png" }""", "pictures.colour: a picture on this computer");
        Refuses($$"""{{Sheet}}, "pictures": { "colour": "" }""", "pictures.colour");
        Refuses($$"""{{Sheet}}, "pictures": { }""", "pictures: ");
        Refuses($$"""{{Triangle}}, "pictures": { "colour": "a.png" }""", "no UV layer");
        Assert.Contains(
            "on disk",
            Assert.ThrowsAny<FileFormatException>(() => Read($$"""{{Sheet}}, "pictures": { "colour": "a.png" }""")).Message,
            StringComparison.Ordinal
        );
        Assert.ThrowsAny<ModelLimitExceededException>(() =>
            ReadHere($$"""{{Sheet}}, "pictures": { "colour": "a.png" }""", new PolygonLimits { MaxPictureBytes = 1 })
        );

        void Refuses(string members, string said) =>
            Assert.Contains(
                said,
                Assert.ThrowsAny<FileFormatException>(() => ReadHere(members)).Message,
                StringComparison.Ordinal
            );
    }

    private const string Bones =
        """ "bones": [{ "name": "hip", "place": [0,0,0] }, { "name": "leg", "parent": "hip", "place": [0,0,1] }] """;

    /// <summary>Three cubes of 2 in a row along x, round 0, 5 and 8, each with a bone at its near end that hangs on the last.</summary>
    private static PolygonMesh Arm(bool root = false)
    {
        PolygonMesh cubes = Together(Cube(), Scaled(Cube(), 1, new Vector3(5, 0, 0)), Scaled(Cube(), 1, new Vector3(8, 0, 0)));
        PolygonBone[] bones =
        [
            new("arm", -1, default, Quaternion.Identity),
            new("hand", 0, new Vector3(4, 0, 0), Quaternion.Identity),
            new("finger", 1, new Vector3(7, 0, 0), Quaternion.Identity),
        ];
        return cubes.With(
            skin: new PolygonSkin
            {
                Bones = root ? [.. bones, new("root", -1, default, Quaternion.Identity)] : bones,
                Weights = Enumerable
                    .Range(0, 24)
                    .Select(i => new JointInfluences((ushort)(i / 8), 0, 0, 0, Vector4.UnitX))
                    .ToArray(),
            }
        );
    }

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"{expected} expected, {actual} is there");

    private string In(string name) => Path.Combine(_folder, name);

    private PolygonMeshFile ReadHere(string members, PolygonLimits? limits = null)
    {
        File.WriteAllText(In("mesh.json"), "{" + members + "}");
        return PolygonMeshFile.Read(In("mesh.json"), limits);
    }
}
