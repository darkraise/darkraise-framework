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

    private string In(string name) => Path.Combine(_folder, name);

    private PolygonMeshFile ReadHere(string members, PolygonLimits? limits = null)
    {
        File.WriteAllText(In("mesh.json"), "{" + members + "}");
        return PolygonMeshFile.Read(In("mesh.json"), limits);
    }
}
