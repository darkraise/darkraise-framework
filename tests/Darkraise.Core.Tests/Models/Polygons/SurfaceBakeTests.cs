using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Editing;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

public sealed class SurfaceBakeTests
{
    private static readonly Vector3 Red = new(1, 0, 0);
    private static readonly Vector3 Green = new(0, 1, 0);
    private static readonly Vector3 Blue = new(0, 0, 1);

    // The square's UVs as it lies, and with the picture turned by a quarter.
    private static readonly Vector2[] Straight = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)];
    private static readonly Vector2[] Turned = [new(1, 0), new(1, 1), new(0, 1), new(0, 0)];

    [Fact]
    public void ACubeOfSixColours_GetsThemOnItsNewSheet()
    {
        Vector3[] colours = [Red, Green, Blue, Red + Green, Green + Blue, Vector3.One];
        PolygonMesh cube = Painted(Triangled(Cube()), face => face / 2, colours);
        PolygonMesh laid = new UnwrapStep(128).Run(cube);

        BakedPictures baked = SurfaceBake.Of(laid, cube, new BakeStep("", 128));

        byte[] picture = Pixels(baked.Colour);
        for (int triangle = 0; triangle < 12; triangle++)
            Assert.Equal(colours[triangle / 2], Texel(picture, 128, Middle(laid, triangle)) / 255);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABumpOfTheSource_ShowsInTheNormals(bool turned)
    {
        // A gable along y: it rises to the middle of x and falls behind it, a tenth as high as half the square is wide.
        PolygonMesh gable = Of(
            [new(0, 0, 0), new(0.5f, 0, 0.05f), new(1, 0, 0), new(0, 1, 0), new(0.5f, 1, 0.05f), new(1, 1, 0)],
            [0, 1, 4, 3],
            [1, 2, 5, 4]
        );
        gable = gable.With(normals: gable.Corners.ToArray().Select((_, i) => Lean(i < 4 ? -0.1f : 0.1f)).ToArray());
        PolygonMesh square = Square(turned ? Turned : Straight);

        BakedPictures baked = SurfaceBake.Of(square, gable, new BakeStep("", 64, Out: 0.1f, In: 0.1f));

        AssertNear(Lean(-0.1f), NormalAt(square, baked, new Vector2(0.2f, 0.6f), turned));
        AssertNear(Lean(0.1f), NormalAt(square, baked, new Vector2(0.8f, 0.3f), turned));

        static Vector3 Lean(float x) => Vector3.Normalize(new Vector3(x, 0, 1));
    }

    [Theory]
    [InlineData(1e6f, 1e-42f, 64)]
    [InlineData(1e4f, 1e-38f, 1024)]
    public void ASliverOnTheSheet_IsBakedToo(float far, float near, int size)
    {
        // Next to no area, so that where a dot lies in it is no number.
        PolygonMesh mesh = Of([new(0, 0, 0), new(1, 0, 0.3f), new(0, 1, 0.7f)], [0, 1, 2])
            .With(uvs: [new PolygonLayer<Vector2>("UVMap", new Vector2[] { new(0, 1), new(far, 1 - far), new(near, 1) })]);

        BakedPictures baked = SurfaceBake.Of(mesh, mesh, new BakeStep("", size));

        Assert.Equal(size * size * 4, Pixels(baked.Normals).Length);
    }

    [Fact]
    public void AFlatSource_GivesAFlatMap()
    {
        PolygonMesh square = Square(Straight);

        byte[] normals = Pixels(SurfaceBake.Of(square, square, new BakeStep("", 16)).Normals);

        Assert.All(Enumerable.Range(0, 256), at => Assert.Equal([128, 128, 255], normals[(at * 4)..((at * 4) + 3)]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheSourcesOwnNormalMap_ComesThrough(bool turned)
    {
        // The whole map leans towards growing U by 0.6 and towards growing V by 0.
        var map = new PolygonPicture(Picture(204, 128, 230), TextureSampler.Default);
        PolygonMesh source = Square(Straight).With(materials: [new PolygonMaterial("a", Vector3.One) { NormalPicture = map }]);
        PolygonMesh square = Square(turned ? Turned : Straight);

        BakedPictures baked = SurfaceBake.Of(square, source, new BakeStep("", 32));

        AssertNear(new Vector3(0.6f, 0, 0.8f), NormalAt(square, baked, new Vector2(0.4f, 0.7f), turned));
    }

    [Fact]
    public void Metal_IsTakenByItsBaseColour_AndAPictureIsTinted()
    {
        var model = new Model
        {
            Nodes = [new ModelNode { Mesh = 0 }],
            SceneRoots = [0],
            Images = [new ModelImage { Data = Picture(255, 0, 255) }],
            Textures = [new ModelTexture(0, TextureSampler.Default)],
            Materials =
            [
                new ModelMaterial
                {
                    BaseColorFactor = new Vector4(1, 1, 0, 1),
                    BaseColorTexture = new TextureSlot(0, 0),
                    MetallicFactor = 1,
                    RoughnessFactor = 0,
                },
            ],
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(1, 0, -1), new(0, 0, -1) },
                            TexCoords = [new Vector2[] { new(0, 1), new(1, 1), new(1, 0), new(0, 0) }],
                            Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
                            Material = 0,
                        },
                    ],
                },
            ],
        };

        BakedPictures baked = SurfaceBake.Of(Square(Straight), PolygonModel.Open(model), new BakeStep("", 8));

        Assert.Equal(new Vector3(255, 0, 0), Texel(Pixels(baked.Colour), 8, new Vector2(0.5f)));
    }

    [Fact]
    public void TheColoursOfTheSourcesPoints_AreInThePicture_AndNoLongerOnTheMesh()
    {
        // Half as bright in linear light is 188 of 255.
        PolygonMesh square = Square(Straight);
        PolygonMesh source = Painted(square, _ => 0, [Red])
            .With(
                colours:
                [
                    new PolygonLayer<Vector4>("Colour", Enumerable.Repeat(new Vector4(0.5f, 1, 1, 1), 4).ToArray()),
                    new PolygonLayer<Vector4>("Other", new Vector4[4]),
                ]
            );
        var work = new PolygonWork(source);
        work.Do(new KeepStep("a"));

        work.Do(new BakeStep("a", 16));

        byte[] picture = Pixels(work.Baked!.Colour);
        Assert.All(Enumerable.Range(0, 256), at => Assert.Equal([188, 0, 0], picture[(at * 4)..((at * 4) + 3)]));
        Assert.Empty(work.Mesh.Colours);
    }

    [Fact]
    public void ThePicturesThatFacesShow_AreCountedTogether_BeforeOneIsOpened()
    {
        // Pictures of 16 pixels each; one that two materials share counts once. Two triangles, each with a material of its own.
        PolygonPicture shared = Of();
        PolygonMesh square = With(
            Triangled(Square(Straight)),
            Straight[0],
            Straight[1],
            Straight[2],
            Straight[0],
            Straight[2],
            Straight[3]
        );

        Source(Of(), 1).CheckPictures(new PolygonLimits { MaxPicturePixels = 32 });
        Source(new PolygonPicture(new byte[] { 1 }, TextureSampler.Default), 1)
            .CheckPictures(new PolygonLimits { MaxPicturePixels = 16 });
        var work = new PolygonWork(Source(Of(), 1), new PolygonLimits { MaxPicturePixels = 31 });
        work.Do(new KeepStep("a"));
        string said = Assert.Throws<ModelLimitExceededException>(() => work.Do(new BakeStep("a", 8))).Message;

        Assert.StartsWith("steps[1]: bake: the pictures of the mesh have 32 pixels", said, StringComparison.Ordinal);
        // The second material's own picture is nowhere to be seen when the only face has the first.
        Source(Of(), 0).CheckPictures(new PolygonLimits { MaxPicturePixels = 16 });
        Assert.Single(Source(Of(), 0).ToModel().Images);
        Assert.Equal(2, Source(Of(), 1).ToModel().Images.Count);

        static PolygonPicture Of() => new(Picture(1, 2, 3), TextureSampler.Default);

        PolygonMesh Source(PolygonPicture other, int material) =>
            new()
            {
                Name = square.Name,
                Points = square.Points,
                Sizes = square.Sizes,
                Corners = square.Corners,
                Uvs = square.Uvs,
                FaceMaterials = new[] { 0, material },
                Materials =
                [
                    new PolygonMaterial("a", Vector3.One) { ColourPicture = shared },
                    new PolygonMaterial("b", Vector3.One) { ColourPicture = shared, NormalPicture = other },
                ],
            };
    }

    [Fact]
    public void ALargePictureOrMargin_IsRefused_AlsoWithoutAFile()
    {
        PolygonMesh square = Square(Straight);
        var work = new PolygonWork(square, new PolygonLimits { MaxTexels = 32 });
        work.Do(new KeepStep("a"));

        string said = Assert.Throws<ModelLimitExceededException>(() => work.Do(new BakeStep("a", 33))).Message;

        Assert.StartsWith("steps[1]: bake: ", said, StringComparison.Ordinal);
        Assert.Throws<ArgumentOutOfRangeException>(() => SurfaceBake.Of(square, square, new BakeStep("", 16_385)));
        Assert.Throws<ArgumentOutOfRangeException>(() => SurfaceBake.Of(square, square, new BakeStep("", 8, Margin: 65)));
    }

    [Fact]
    public void OfWallsBehindEachOther_TheNearOneIsTaken_AndOneSeenFromBehindIsPassed()
    {
        PolygonMesh square = Square(Straight);
        PolygonMesh walls = Painted(
            Together(Raised(square, 0), Raised(square, -0.01f), Reversed(Raised(square, 0.01f))),
            face => face,
            [Red, Blue, Green]
        );
        PolygonMesh below = Painted(Raised(square, -0.3f), _ => 0, [Blue]);

        Assert.Equal(Red * 255, Texel(Pixels(SurfaceBake.Of(square, walls, new BakeStep("", 8)).Colour), 8, new Vector2(0.5f)));
        // Nothing within reach: the nearest place, however far.
        Assert.Equal(Blue * 255, Texel(Pixels(SurfaceBake.Of(square, below, new BakeStep("", 8)).Colour), 8, new Vector2(0.5f)));
    }

    [Fact]
    public void TheMargin_GoesOnWithTheRim_AndTheMaskCoversBoth()
    {
        // The square takes 16 by 16 texels in the middle of 64; with a margin of 5 that is 26 by 26.
        PolygonMesh square = Square([.. Straight.Select(uv => new Vector2(0.375f) + (uv / 4))]);
        PolygonMesh source = Painted(square, _ => 0, [Red]);

        BakedPictures baked = SurfaceBake.Of(square, source, new BakeStep("", 64, Margin: 5));

        (byte[] colours, byte[] mask) = (Pixels(baked.Colour), Pixels(baked.Mask));
        for (int at = 0; at < 64 * 64; at++)
        {
            bool covered = at % 64 is >= 19 and < 45 && at / 64 is >= 19 and < 45;
            Assert.Equal(covered ? 255 : 0, mask[at * 4]);
            Assert.Equal(covered ? 255 : 0, colours[at * 4]);
        }
    }

    [Fact]
    public void OneThreadAndEight_GiveTheSameBytes()
    {
        PolygonMesh ball = new SoftenStep(2, []).Run(Cube());
        ball = Painted(ball, face => face % 3, [Red, Green, Blue]);
        PolygonMesh laid = new UnwrapStep(128).Run(new ReduceStep(60).Run(ball));
        var step = new BakeStep("", 128, Out: 0.1f, In: 0.1f);

        BakedPictures one = SurfaceBake.Of(laid, ball, step, 1, default);
        BakedPictures eight = SurfaceBake.Of(laid, ball, step, 8, default);

        Assert.Equal(one.Colour.ToArray(), eight.Colour.ToArray());
        Assert.Equal(one.Normals.ToArray(), eight.Normals.ToArray());
        Assert.Equal(one.Mask.ToArray(), eight.Mask.ToArray());
    }

    [Fact]
    public void InAWork_ThePicturesBecomeTheMeshsOwn()
    {
        PolygonMeshFile file = Read(
            $$"""
            {{Triangle}}, "steps": [{ "do": "keep", "as": "before" }, { "do": "unwrap", "size": 64 },
              { "do": "bake", "from": "before", "size": 32, "margin": 2, "out": 0.5, "in": 0.25 }]
            """
        );
        Assert.Equal(new BakeStep("before", 32, 2, 0.5f, 0.25f), file.Steps[2]);
        Assert.Equal(file.Steps, PolygonMeshFile.Read(Write(file)).Steps);
        var work = new PolygonWork(file.Mesh);
        Assert.Null(work.Baked);

        foreach (PolygonStep step in file.Steps)
            work.Do(step);

        PolygonMaterial material = Assert.Single(work.Mesh.Materials);
        Assert.Equal(work.Baked!.Colour, material.ColourPicture!.Data);
        Assert.Equal(work.Baked.Normals, material.NormalPicture!.Data);
        Assert.Equal(32, work.Baked.Size);
        Assert.Equal(3, work.Mesh.Normals.Length);
    }

    [Fact]
    public void InAWork_ACoarseMeshFacesAsItsSourceDoes()
    {
        // A piece of a ball, of 1,800 triangles; at most 60 are left, lying as it comes.
        PolygonMesh dome = Triangled(Grid(30, 30, (_, _) => 0));
        Vector3[] points = Array.ConvertAll(
            dome.Points.ToArray(),
            p => Raised(new Vector3((p.X / 30) - 0.5f, (p.Y / 30) - 0.5f, 0))
        );
        dome = dome.With(points: points);
        dome = dome.With(normals: Array.ConvertAll(dome.Corners.ToArray(), corner => Facing(points[corner])));
        var work = new PolygonWork(dome);

        foreach (
            PolygonStep step in (PolygonStep[])
                [
                    new KeepStep("before"),
                    new WeldStep(0.0005f, Bare: true),
                    new ReduceStep(60),
                    new UnwrapStep(64),
                    new BakeStep("before", 64),
                ]
        )
            work.Do(step);

        PolygonMesh made = work.Mesh;
        Assert.InRange(made.Sizes.Length, 20, 60);
        for (int corner = 0; corner < made.Corners.Length; corner++)
        {
            Vector3 wanted = Facing(made.Points.Span[made.Corners.Span[corner]]);
            Assert.InRange(Vector3.Dot(wanted, made.Normals.Span[corner]), 0.999f, 1.001f);
        }

        // A surface without an edge gets none: the corners of a point face one way.
        Assert.Equal(
            made.Corners.ToArray().Distinct().Count(),
            made.Corners.ToArray().Zip(made.Normals.ToArray()).Distinct().Count()
        );

        static Vector3 Raised(Vector3 p) => p with { Z = MathF.Sqrt(1 - (p.X * p.X) - (p.Y * p.Y)) };
        static Vector3 Facing(Vector3 p) => Vector3.Normalize(Raised(p));
    }

    [Fact]
    public void InAWork_AnEdgeOfTheSourceStaysAnEdge()
    {
        PolygonMesh cube = Triangled(Cube());
        Vector3[] faces = [.. FacesOf(cube).SelectMany(face => Enumerable.Repeat(FacingOf(cube, face), face.Length))];
        var work = new PolygonWork(cube.With(normals: faces));

        foreach (
            PolygonStep step in (PolygonStep[])
                [new KeepStep("before"), new WeldStep(0.0005f, Bare: true), new UnwrapStep(64), new BakeStep("before", 64)]
        )
            work.Do(step);

        Vector3[] made = [.. FacesOf(work.Mesh).SelectMany(face => Enumerable.Repeat(FacingOf(work.Mesh, face), face.Length))];
        Assert.Equal(8, work.Mesh.Points.Length);
        for (int corner = 0; corner < made.Length; corner++)
            Assert.InRange(Vector3.Dot(made[corner], work.Mesh.Normals.Span[corner]), 0.9999f, 1.0001f);

        static Vector3 FacingOf(PolygonMesh mesh, int[] face)
        {
            ReadOnlySpan<Vector3> points = mesh.Points.Span;
            return Vector3.Normalize(Vector3.Cross(points[face[1]] - points[face[0]], points[face[2]] - points[face[0]]));
        }
    }

    [Theory]
    [InlineData("""{ "do": "bake", "from": "a", "size": 8 }""", "steps[0].from: no mesh is kept before")]
    [InlineData("""{ "do": "keep", "as": "old" }, { "do": "bake", "from": "odl", "size": 8 }""", "nearest is 'old'")]
    [InlineData("""{ "do": "keep", "as": "a" }, { "do": "bake", "from": "a", "size": 9999 }""", "steps[1].size")]
    [InlineData("""{ "do": "keep", "as": "a" }, { "do": "bake", "from": "a", "size": 8, "margin": 65 }""", "steps[1].margin")]
    [InlineData("""{ "do": "weld", "bare": true }, { "do": "bake", "from": "a", "size": 8 }""", "steps[1]: there is no UV layer")]
    public void WhatCannotBeBaked_IsRefusedAtItsPlace(string steps, string said)
    {
        string file = $$"""{{Triangle}}, "uvs": [{ "name": "m", "values": [0,0, 1,0, 1,1] }], "steps": [{{steps}}]""";

        Assert.Contains(said, Assert.ThrowsAny<FileFormatException>(() => Read(file)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ShadingAfterABake_IsRefusedAtItsPlace()
    {
        const string layers = """
            , "uvs": [{ "name": "m", "values": [0,0, 1,0, 1,1] }], "colours": [{ "name": "c", "values": [1,1,1,1, 1,1,1,1, 1,1,1,1] }]
            """;
        const string bake = """{ "do": "keep", "as": "a" }, { "do": "bake", "from": "a", "size": 8 }""";
        const string shade = """{ "do": "shade", "distance": 1 }""";

        Assert.Equal(3, Read($"{Triangle}{layers}, \"steps\": [{shade}, {bake}]").Steps.Count);
        var error = Assert.Throws<MalformedFileException>(() => Read($"{Triangle}{layers}, \"steps\": [{bake}, {shade}]"));

        Assert.StartsWith("steps[2]: there is no layer in 'colours'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnreadablePicture_IsNamed_AndAStopIsHeard()
    {
        PolygonMesh square = Square(Straight);
        var broken = new PolygonPicture(new byte[] { 1, 2, 3 }, TextureSampler.Default);
        PolygonMesh source = square.With(materials: [new PolygonMaterial("oak", Vector3.One) { ColourPicture = broken }]);

        string said = Assert.Throws<MalformedFileException>(() => SurfaceBake.Of(square, source, new BakeStep("", 8))).Message;

        Assert.Contains("'oak'", said, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => new BakeStep("", 8).Run(square));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            SurfaceBake.Of(square, square, new BakeStep("", 8), new CancellationToken(canceled: true))
        );
    }

    /// <summary>A square of one metre on the ground, seen from above.</summary>
    private static PolygonMesh Square(Vector2[] uvs) =>
        With(Of([new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0)], [0, 1, 2, 3]), uvs);

    private static PolygonMesh Raised(PolygonMesh mesh, float by) => Scaled(mesh, 1, new Vector3(0, 0, by));

    private static PolygonMesh Painted(PolygonMesh mesh, Func<int, int> material, Vector3[] colours) =>
        new()
        {
            Name = mesh.Name,
            Points = mesh.Points,
            Sizes = mesh.Sizes,
            Corners = mesh.Corners,
            Uvs = mesh.Uvs,
            Materials = [.. colours.Select((colour, i) => new PolygonMaterial($"m{i}", colour))],
            FaceMaterials = Enumerable.Range(0, mesh.Sizes.Length).Select(material).ToArray(),
        };

    /// <summary>The middle of a triangle on the sheet.</summary>
    private static Vector2 Middle(PolygonMesh mesh, int triangle)
    {
        ReadOnlySpan<Vector2> uvs = mesh.Uvs[0].Values.Span.Slice(triangle * 3, 3);
        return (uvs[0] + uvs[1] + uvs[2]) / 3;
    }

    /// <summary>The normal an engine makes of the map at a place of the square.</summary>
    private static Vector3 NormalAt(PolygonMesh square, BakedPictures baked, Vector2 place, bool turned)
    {
        Vector2 uv = turned ? new Vector2(1 - place.Y, place.X) : place;
        Vector3 read = (Texel(Pixels(baked.Normals), baked.Size, uv) / 127.5f) - Vector3.One;
        int[] corners = [0, 1, 2];
        Vector4 tangent = MikkTangents.Of(
            [.. corners.Select(corner => square.Points.Span[corner])],
            [.. corners.Select(_ => Vector3.UnitZ)],
            [.. corners.Select(corner => square.Uvs[0].Values.Span[corner])]
        )[0];
        var along = new Vector3(tangent.X, tangent.Y, tangent.Z);
        return Vector3.Normalize(
            (along * read.X) + (Vector3.Cross(Vector3.UnitZ, along) * tangent.W * read.Y) + (Vector3.UnitZ * read.Z)
        );
    }

    private static void AssertNear(Vector3 expected, Vector3 found) =>
        Assert.True(Vector3.Distance(expected, found) < 0.012f, $"{found}, expected {expected}");

    /// <summary>Red, green and blue at a place of the sheet, whose V runs up.</summary>
    private static Vector3 Texel(byte[] picture, int size, Vector2 uv)
    {
        int at = (((int)((1 - uv.Y) * size) * size) + (int)(uv.X * size)) * 4;
        return new Vector3(picture[at], picture[at + 1], picture[at + 2]);
    }

    private static byte[] Pixels(ReadOnlyMemory<byte> png)
    {
        using PixelBuffer buffer = CodecRegistry
            .CreateDefault()
            .DecodeToBuffer(ByteSource.FromMemory(png), target: PixelFormat.Rgba8);
        byte[] pixels = new byte[buffer.Width * buffer.Height * 4];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..(buffer.Width * 4)].CopyTo(pixels.AsSpan(y * buffer.Width * 4));
        return pixels;
    }

    /// <summary>A picture of one colour, 4 by 4 texels.</summary>
    internal static byte[] Picture(byte red, byte green, byte blue)
    {
        byte[] texels = [.. Enumerable.Repeat(new[] { red, green, blue }, 16).SelectMany(texel => texel)];
        using PixelBuffer buffer = PixelBuffer.Wrap(texels, 4, 4, PixelFormat.Rgb8, 12);
        using var png = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(buffer)], png, new EncoderOptions());
        return png.ToArray();
    }
}
