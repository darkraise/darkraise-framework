using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rendering;

namespace Darkraise.Tests.Models.Rendering;

// The camera looks straight down from y = 5 with a 90° field of view and -Z up in the image, so the floor y = 0 shows
// x and z from -5 to 5 across a 41×41 image: pixel centre k lies at (k + 0.5 - 20.5) / 4.1, and pixel 20 is on x = 0
// (or z = 0).
public sealed class GridTests
{
    private static readonly byte[] Black = [0, 0, 0, 255];

    [Fact]
    public void Grid_DrawsLinesAtEachCell_WithTheAxesInTheirColours()
    {
        PixelBuffer target = Render(new Model(), Grid());

        Assert.Equal(Black, Pixel(target, 22, 22));
        byte[] zAxis = Pixel(target, 20, 10);
        Assert.True(zAxis[2] > 150 && zAxis[0] < 100, $"the Z axis is blue: {string.Join(",", zAxis)}");
        byte[] xAxis = Pixel(target, 10, 20);
        Assert.True(xAxis[0] > 150 && xAxis[2] < 100, $"the X axis is red: {string.Join(",", xAxis)}");
        byte[] line = Pixel(target, 24, 10);
        Assert.True(
            line[0] > 60 && line[0] == line[1] && line[1] == line[2],
            $"the line x = 1 is grey: {string.Join(",", line)}"
        );
    }

    [Fact]
    public void Grid_FadesOutPastItsRadius()
    {
        PixelBuffer target = Render(new Model(), Grid() with { Radius = 2 });

        Assert.True(Pixel(target, 24, 18)[0] > 60, "x = 1 near the centre");
        Assert.Equal(Black, Pixel(target, 36, 8));
    }

    [Fact]
    public void Grid_IsHiddenByASurfaceAboveIt_AndDrawnOverOneBelowIt()
    {
        Model model = Scene(Floor(1, -0.5f, 0.5f, new Vector4(0, 1, 0, 1)), Floor(-1, -4, 4, new Vector4(1, 0, 1, 1)));

        PixelBuffer target = Render(model, Grid());

        Assert.Equal(new byte[] { 0, 255, 0, 255 }, Pixel(target, 20, 20));
        Assert.Equal(new byte[] { 255, 0, 255, 255 }, Pixel(target, 26, 26));
        Assert.NotEqual(new byte[] { 255, 0, 255, 255 }, Pixel(target, 24, 10));
    }

    [Theory]
    [InlineData(1f, 1f)]
    [InlineData(0.1f, 0.1f)]
    [InlineData(30f, 10f)]
    public void For_SitsUnderTheModel_WithAPowerOfTenCell(float halfSize, float cell)
    {
        var bounds = new ModelBounds(new Vector3(-halfSize, 2, -halfSize), new Vector3(halfSize, 2 + (2 * halfSize), halfSize));

        FloorGrid grid = FloorGrid.For(bounds);

        Assert.Equal(2, grid.Height);
        Assert.Equal(cell, grid.CellSize, 1e-6f);
        Assert.Equal(bounds.Center, grid.Center);
        Assert.True(grid.Radius >= bounds.Size.Length() * 2, $"radius {grid.Radius}");
    }

    private static FloorGrid Grid() =>
        new()
        {
            Height = 0,
            CellSize = 1,
            Radius = 100,
        };

    private static PixelBuffer Render(Model model, FloorGrid grid)
    {
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(model);
        PixelBuffer target = PixelBuffer.Allocate(41, 41, PixelFormat.Bgra8);
        var camera = new ModelCamera
        {
            Position = new Vector3(0, 5, 0),
            Target = Vector3.Zero,
            Up = -Vector3.UnitZ,
            VerticalFieldOfView = MathF.PI / 2,
        };
        var options = new RenderOptions
        {
            Mode = RenderMode.Unlit,
            Background = new RenderColor(0, 0, 0, 255),
            Grid = grid,
        };
        renderer.Render(prepared, camera, target, options);
        return target;
    }

    private static byte[] Pixel(PixelBuffer target, int x, int y)
    {
        ReadOnlySpan<byte> bgra = target.GetRow(0, y).Slice(x * 4, 4);
        return [bgra[2], bgra[1], bgra[0], bgra[3]];
    }

    // A square on the plane y = height, counter-clockwise as seen from above.
    private static (MeshPrimitive, Vector4) Floor(float height, float from, float to, Vector4 color) =>
        (
            new MeshPrimitive
            {
                Positions = new[]
                {
                    new Vector3(from, height, to),
                    new Vector3(to, height, to),
                    new Vector3(to, height, from),
                    new Vector3(from, height, from),
                },
                Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
            },
            color
        );

    private static Model Scene(params (MeshPrimitive Primitive, Vector4 Color)[] parts) =>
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
                                    Material = i,
                                },
                            ],
                        }
                ),
            ],
            Materials = [.. parts.Select(part => new ModelMaterial { BaseColorFactor = part.Color })],
            Nodes = [.. parts.Select((_, i) => new ModelNode { Mesh = i })],
        };
}
