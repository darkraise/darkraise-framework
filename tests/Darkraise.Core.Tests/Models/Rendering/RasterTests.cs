using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rendering;

namespace Darkraise.Tests.Models.Rendering;

// The camera sits at the origin looking down -Z with a 90° field of view, so on the plane z = -1 a point's model
// X and Y are its NDC coordinates, and in an 8×8 image pixel centre k lies at NDC -0.875 + 0.25k (X) and 0.875 - 0.25k (Y).
public sealed class RasterTests
{
    private static readonly byte[] Red = [255, 0, 0, 255];
    private static readonly byte[] Green = [0, 255, 0, 255];
    private static readonly byte[] Clear = [0, 0, 0, 0];

    // The second row reaches far past the guard band, where unclipped snapped coordinates would overflow.
    [Theory]
    [InlineData(3f)]
    [InlineData(1e6f)]
    public void Raster_LeavesNoGapAlongSharedEdgesOrAtTileBorders(float halfExtent)
    {
        Model model = Scene((Quad(-halfExtent, -halfExtent, halfExtent, halfExtent, -1), new Vector4(1, 0, 0, 1)));

        using PixelBuffer target = Render(model, 130, 70);

        for (int y = 0; y < 70; y++)
        for (int x = 0; x < 130; x++)
            Assert.Equal(Red, Pixel(target, x, y));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Raster_GivesAPixelCentreOnASharedEdgeToTheTriangleOnItsLeftOrTopSideOnly(bool horizontal)
    {
        // The first quad ends and the second starts at the centres of column 2 (or row 2); the first is drawn first,
        // so the second owns that line only if the first quad's right (or bottom) edge excludes it.
        Model model = horizontal
            ? Scene((Quad(-2, 0.375f, 2, 2, -1), new Vector4(1, 0, 0, 1)), (Quad(-2, -2, 2, 0.375f, -1), new Vector4(0, 1, 0, 1)))
            : Scene(
                (Quad(-2, -2, -0.375f, 2, -1), new Vector4(1, 0, 0, 1)),
                (Quad(-0.375f, -2, 2, 2, -1), new Vector4(0, 1, 0, 1))
            );

        using PixelBuffer target = Render(model, 8, 8);

        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
            Assert.Equal((horizontal ? y : x) < 2 ? Red : Green, Pixel(target, x, y));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Raster_KeepsTheNearestSurfaceWhicheverIsDrawnFirst(bool nearFirst)
    {
        var far = (Quad(-4, -4, 4, 4, -2), new Vector4(1, 0, 0, 1));
        var near = (Quad(-2, -2, 0, 2, -1), new Vector4(0, 1, 0, 1));
        Model model = nearFirst ? Scene(near, far) : Scene(far, near);

        using PixelBuffer target = Render(model, 8, 8);

        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
            Assert.Equal(x < 4 ? Green : Red, Pixel(target, x, y));
    }

    [Fact]
    public void Raster_ClipsAFloorThatPassesBehindTheCameraAtTheNearPlane()
    {
        var floor = new MeshPrimitive
        {
            Positions = new[]
            {
                new Vector3(-100, -1, 10),
                new Vector3(100, -1, 10),
                new Vector3(100, -1, -50),
                new Vector3(-100, -1, -50),
            },
            Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
        };
        Model model = Scene((floor, new Vector4(1, 0, 0, 1)));

        using PixelBuffer target = Render(model, 8, 8);

        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
            Assert.Equal(y < 4 ? Clear : Red, Pixel(target, x, y));
    }

    [Theory]
    [InlineData(3f)]
    [InlineData(-200f)]
    public void Raster_DrawsNothingBehindTheCameraOrBeyondTheFarPlane(float z)
    {
        Model model = Scene((Quad(-500, -500, 500, 500, z), new Vector4(1, 0, 0, 1)));

        using PixelBuffer target = Render(model, 8, 8);

        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
            Assert.Equal(Clear, Pixel(target, x, y));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Raster_DrawsAClockwiseTriangleOnlyWhenItsMaterialIsDoubleSided(bool doubleSided)
    {
        MeshPrimitive front = Quad(-2, -2, 2, 2, -1);
        var back = new MeshPrimitive { Positions = front.Positions, Indices = new uint[] { 0, 2, 1, 0, 3, 2 } };
        Model model = SceneOf([
            (back, new ModelMaterial { BaseColorFactor = new Vector4(1, 0, 0, 1), DoubleSided = doubleSided }),
        ]);

        using PixelBuffer target = Render(model, 8, 8);

        Assert.Equal(doubleSided ? Red : Clear, Pixel(target, 3, 5));
    }

    [Fact]
    public void Shade_MultipliesTheBaseColourByTheVertexColourAndEncodesItAsSrgb()
    {
        MeshPrimitive quad = Quad(-2, -2, 2, 2, -1);
        var coloured = new MeshPrimitive
        {
            Positions = quad.Positions,
            Indices = quad.Indices,
            Colors = Enumerable.Repeat(new Vector4(1, 1, 0.5f, 1), 4).ToArray(),
        };
        Model model = Scene((coloured, new Vector4(0.5f, 0.25f, 1, 1)));

        using PixelBuffer target = Render(model, 8, 8);

        Assert.Equal(new byte[] { 188, 137, 188, 255 }, Pixel(target, 5, 2));
    }

    [Fact]
    public void Shade_InterpolatesVertexColoursPerspectiveCorrectly()
    {
        // A wall on the plane z = -1 - x, its red rising linearly in model X from 0 at x = -0.5 to 1 at x = 1. The
        // pixel at NDC X s sees the wall at x = s / (1 - s); interpolating linearly in screen space would differ.
        var wall = new MeshPrimitive
        {
            Positions = new[]
            {
                new Vector3(-0.5f, -2, -0.5f),
                new Vector3(1, -2, -2),
                new Vector3(1, 2, -2),
                new Vector3(-0.5f, 2, -0.5f),
            },
            Colors = new[] { new Vector4(0, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(0, 0, 0, 1) },
            Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
        };
        Model model = Scene((wall, Vector4.One));

        using PixelBuffer target = Render(model, 8, 8);

        foreach (int column in new[] { 1, 4 })
        {
            float s = -0.875f + (0.25f * column);
            float x = s / (1 - s);
            byte[] pixel = Pixel(target, column, 4);
            Assert.InRange(pixel[0], Srgb((x + 0.5f) / 1.5f) - 1, Srgb((x + 0.5f) / 1.5f) + 1);
            Assert.Equal(new byte[] { 0, 0, 255 }, pixel[1..]);
        }
    }

    [Fact]
    public void Render_StopsWhenCancelled()
    {
        Model model = Scene((Quad(-2, -2, 2, 2, -1), Vector4.One));
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(model);
        using PixelBuffer target = PixelBuffer.Allocate(8, 8, PixelFormat.Bgra8);

        Assert.Throws<OperationCanceledException>(() =>
            renderer.Render(prepared, Camera(), target, new RenderOptions(), new CancellationToken(canceled: true))
        );
    }

    // A prepared model keeps its last frame's buffers for the next: a frame of another size, or one where the triangles
    // fall elsewhere, draws as on a freshly prepared model.
    [Fact]
    public void Render_DrawsEachFrameOfAPreparedModelAsAFreshlyPreparedOneWould()
    {
        Model model = Scene(
            (Quad(-3, -2, 0.5f, 2, -2), new Vector4(1, 0, 0, 1)),
            (Quad(-0.5f, -1, 3, 1.5f, -1.5f), new Vector4(0, 1, 0, 1))
        );
        (int Width, int Height, ModelCamera Camera)[] frames =
        [
            (64, 40, Camera()),
            (200, 130, Camera()),
            (200, 130, Camera() with { Target = new Vector3(0.6f, -0.3f, -1) }),
            (200, 130, Camera() with { Target = Vector3.UnitZ }),
            (130, 200, Camera()),
        ];
        var renderer = new SoftwareRenderer();
        using IPreparedModel reused = renderer.Prepare(model);
        var options = new RenderOptions { Mode = RenderMode.Unlit };

        foreach ((int width, int height, ModelCamera camera) in frames)
        {
            using PixelBuffer actual = PixelBuffer.Allocate(width, height, PixelFormat.Bgra8);
            renderer.Render(reused, camera, actual, options);
            using IPreparedModel fresh = renderer.Prepare(model);
            using PixelBuffer expected = PixelBuffer.Allocate(width, height, PixelFormat.Bgra8);
            renderer.Render(fresh, camera, expected, options);

            for (int y = 0; y < height; y++)
                Assert.Equal(expected.GetRow(0, y).ToArray(), actual.GetRow(0, y).ToArray());
        }
    }

    [Fact]
    public void Render_DrawsFramesOfOnePreparedModelOnSeveralThreadsAtOnce()
    {
        Model model = Scene(
            (Quad(-3, -2, 0.5f, 2, -2), new Vector4(1, 0, 0, 1)),
            (Quad(-0.5f, -1, 3, 1.5f, -1.5f), new Vector4(0, 1, 0, 1))
        );
        var renderer = new SoftwareRenderer();
        var options = new RenderOptions { Mode = RenderMode.Unlit };
        using IPreparedModel shared = renderer.Prepare(model);
        int[] sizes = [40, 64, 90, 130, 200, 64, 40, 130];

        byte[][] actual = new byte[sizes.Length][];
        Parallel.For(
            0,
            sizes.Length * 4,
            new ParallelOptions { MaxDegreeOfParallelism = sizes.Length },
            i =>
            {
                int size = sizes[i % sizes.Length];
                using PixelBuffer target = PixelBuffer.Allocate(size, size, PixelFormat.Bgra8);
                renderer.Render(shared, Camera(), target, options);
                actual[i % sizes.Length] = Bytes(target);
            }
        );

        for (int i = 0; i < sizes.Length; i++)
        {
            using IPreparedModel fresh = renderer.Prepare(model);
            using PixelBuffer expected = PixelBuffer.Allocate(sizes[i], sizes[i], PixelFormat.Bgra8);
            renderer.Render(fresh, Camera(), expected, options);
            Assert.Equal(Bytes(expected), actual[i]);
        }
    }

    private static byte[] Bytes(PixelBuffer image) =>
        [.. Enumerable.Range(0, image.Height).SelectMany(y => image.GetRow(0, y).ToArray())];

    private static ModelCamera Camera() =>
        new()
        {
            Position = Vector3.Zero,
            Target = -Vector3.UnitZ,
            VerticalFieldOfView = MathF.PI / 2,
            Near = 0.1f,
            Far = 100,
        };

    private static PixelBuffer Render(Model model, int width, int height)
    {
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(model);
        PixelBuffer target = PixelBuffer.Allocate(width, height, PixelFormat.Bgra8);
        renderer.Render(prepared, Camera(), target, new RenderOptions { Mode = RenderMode.Unlit });
        return target;
    }

    private static byte[] Pixel(PixelBuffer target, int x, int y)
    {
        ReadOnlySpan<byte> bgra = target.GetRow(0, y).Slice(x * 4, 4);
        return [bgra[2], bgra[1], bgra[0], bgra[3]];
    }

    private static int Srgb(float linear) =>
        (int)MathF.Round(255 * (linear <= 0.0031308f ? 12.92f * linear : (1.055f * MathF.Pow(linear, 1 / 2.4f)) - 0.055f));

    // Counter-clockwise as seen from +Z, the glTF front face.
    private static MeshPrimitive Quad(float x0, float y0, float x1, float y1, float z) =>
        new()
        {
            Positions = new[] { new Vector3(x0, y0, z), new Vector3(x1, y0, z), new Vector3(x1, y1, z), new Vector3(x0, y1, z) },
            Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
        };

    private static Model Scene(params (MeshPrimitive Primitive, Vector4 BaseColor)[] parts) =>
        SceneOf([.. parts.Select(part => (part.Primitive, new ModelMaterial { BaseColorFactor = part.BaseColor }))]);

    // One node per part, drawn in order.
    private static Model SceneOf((MeshPrimitive Primitive, ModelMaterial Material)[] parts) =>
        new()
        {
            Meshes =
            [
                .. parts.Select(
                    (part, i) =>
                        new ModelMesh
                        {
                            Primitives =
                            [
                                new MeshPrimitive
                                {
                                    Positions = part.Primitive.Positions,
                                    Indices = part.Primitive.Indices,
                                    Colors = part.Primitive.Colors,
                                    Material = i,
                                },
                            ],
                        }
                ),
            ],
            Materials = [.. parts.Select(part => part.Material)],
            Nodes = [.. parts.Select((_, i) => new ModelNode { Mesh = i })],
        };
}
