using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Editing;
using Darkraise.Models.Rendering;

namespace Darkraise.Tests.Models.Rendering;

public sealed class ParallelCameraTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(50)]
    public void ASquareHasTheSizeAskedFor_AtAnyDistance(float distance)
    {
        // Two metres of the model on 40 dots: a square of one metre is 20 dots wide.
        using PixelBuffer picture = Render(Scene((0.5f, -1, Vector3.UnitX)), Camera(distance));

        Assert.Equal((10, 10, 29, 29), DrawnBox(picture));
    }

    [Fact]
    public void WhatLiesBehind_IsHidden_AndLooksAsLargeAsWhatIsNear()
    {
        Model model = Scene((0.5f, -30, Vector3.UnitX), (0.25f, -1, Vector3.UnitY), (0.4f, -40, Vector3.UnitZ));

        using PixelBuffer picture = Render(model, Camera(5));

        Assert.Equal((10, 10, 29, 29), DrawnBox(picture));
        Assert.Equal([0, 255, 0], Rgb(picture, 20, 20));
        Assert.Equal([0, 255, 0], Rgb(picture, 15, 15));
        Assert.Equal([255, 0, 0], Rgb(picture, 14, 14));
    }

    [Fact]
    public void AWiderPicture_ShowsMoreToTheSides()
    {
        using PixelBuffer picture = Render(Scene((0.5f, -1, Vector3.UnitX)), Camera(5), width: 80);

        Assert.Equal((30, 10, 49, 29), DrawnBox(picture));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(2f)]
    public void TheRayThroughADot_MeetsWhatIsDrawnThere(float? height)
    {
        Model model = Scene((0.5f, 0, Vector3.UnitX), (0.25f, 0.6f, Vector3.UnitY), (0.9f, -0.7f, Vector3.UnitZ));
        var camera = new ModelCamera
        {
            Position = new Vector3(1.4f, 1.05f, 2.1f),
            ParallelHeight = height,
            Near = 0.1f,
            Far = 20,
        };
        using PixelBuffer picture = Render(model, camera, width: 60);
        var picker = new ModelPicker(model, [Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity]);

        int met = 0;
        for (int at = 0; at < 60 * 40; at++)
        {
            (int x, int y) = (at % 60, at / 60);
            byte[] drawn = Rgb(picture, x, y);
            // A dot at a rim may go to either side.
            if (Beside(x, y).Any(other => !Rgb(picture, other.X, other.Y).SequenceEqual(drawn)))
                continue;
            PickHit? hit = picker.Pick(ModelPicking.RayThrough(camera, x + 0.5f, y + 0.5f, 60, 40));
            Assert.Equal(
                drawn,
                hit is null ? [0, 0, 0] : Enumerable.Range(0, 3).Select(i => i == hit.Value.Mesh ? (byte)255 : (byte)0)
            );
            met += hit is null ? 0 : 1;
        }

        Assert.True(met > 300, $"{met} dots");

        static IEnumerable<(int X, int Y)> Beside(int x, int y) =>
            from v in Enumerable.Range(y - 1, 3)
            from u in Enumerable.Range(x - 1, 3)
            where u is >= 0 and < 60 && v is >= 0 and < 40
            select (u, v);
    }

    [Fact]
    public void AShinyFloor_ThrowsItsLightBackTheSameWayEverywhere()
    {
        // In perspective the shine sits in one place; seen in parallel a flat floor has one colour.
        Model model = Scene((10, 0, Vector3.One));
        var camera = new ModelCamera
        {
            Position = new Vector3(0, 2, 4),
            ParallelHeight = 1,
            Near = 0.1f,
            Far = 100,
        };

        using PixelBuffer picture = Render(model, camera, mode: RenderMode.Shaded);

        byte[] middle = Rgb(picture, 20, 20);
        Assert.All(
            new[] { (0, 0), (39, 0), (0, 39), (39, 39) },
            at => Assert.True(Rgb(picture, at.Item1, at.Item2).Zip(middle).All(pair => Math.Abs(pair.First - pair.Second) <= 1))
        );
    }

    [Fact]
    public void WithoutAHeight_ItIsTheCameraInPerspective()
    {
        var camera = new ModelCamera();

        Assert.Equal(Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, 1.5f, 0.1f, 100), camera.Projection(1.5f));
        Assert.Equal(camera.Position, camera.Eye);
    }

    private static ModelCamera Camera(float distance) =>
        new()
        {
            Position = new Vector3(0, 0, distance),
            ParallelHeight = 2,
            Near = 0.1f,
            Far = 200,
        };

    /// <summary>Squares that face the viewer, each by half its side, where it lies on Z, and its colour.</summary>
    private static Model Scene(params (float Half, float Z, Vector3 Colour)[] squares) =>
        new()
        {
            Nodes = [.. squares.Select((_, i) => new ModelNode { Mesh = i })],
            SceneRoots = [.. squares.Select((_, i) => i)],
            Materials =
            [
                .. squares.Select(square => new ModelMaterial
                {
                    BaseColorFactor = new Vector4(square.Colour, 1),
                    RoughnessFactor = 0.3f,
                    DoubleSided = true,
                }),
            ],
            Meshes =
            [
                .. squares.Select(
                    (square, i) =>
                        new ModelMesh
                        {
                            Primitives =
                            [
                                new MeshPrimitive
                                {
                                    Positions = new Vector3[]
                                    {
                                        new(-square.Half, -square.Half, square.Z),
                                        new(square.Half, -square.Half, square.Z),
                                        new(square.Half, square.Half, square.Z),
                                        new(-square.Half, square.Half, square.Z),
                                    },
                                    Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
                                    Material = i,
                                },
                            ],
                        }
                ),
            ],
        };

    private static PixelBuffer Render(Model model, ModelCamera camera, int width = 40, RenderMode mode = RenderMode.Unlit)
    {
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(model);
        PixelBuffer target = PixelBuffer.Allocate(width, 40, PixelFormat.Bgra8);
        renderer.Render(prepared, camera, target, new RenderOptions { Mode = mode });
        return target;
    }

    private static (int Left, int Top, int Right, int Bottom) DrawnBox(PixelBuffer picture)
    {
        (int, int)[] drawn =
        [
            .. from y in Enumerable.Range(0, picture.Height)
            from x in Enumerable.Range(0, picture.Width)
            where picture.GetRow(0, y)[(x * 4) + 3] != 0
            select (x, y),
        ];
        return (drawn.Min(at => at.Item1), drawn.Min(at => at.Item2), drawn.Max(at => at.Item1), drawn.Max(at => at.Item2));
    }

    private static byte[] Rgb(PixelBuffer picture, int x, int y)
    {
        ReadOnlySpan<byte> bgra = picture.GetRow(0, y).Slice(x * 4, 4);
        return [bgra[2], bgra[1], bgra[0]];
    }
}
