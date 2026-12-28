using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rendering;

namespace Darkraise.Tests.Models.Rendering;

public sealed class QualityTests
{
    // A red quad whose right edge runs through the centres of column 2 of an 8×8 image: supersampled, column 2's
    // left samples are covered and its right ones are not.
    [Theory]
    [InlineData(1, new byte[] { 255, 255, 255, 255 }, new byte[] { 0, 0, 0, 0 })]
    [InlineData(2, new byte[] { 255, 188, 188, 255 }, new byte[] { 255, 0, 0, 128 })]
    [InlineData(4, new byte[] { 255, 188, 188, 255 }, new byte[] { 255, 0, 0, 128 })]
    public void Supersampling_AveragesCoverageInLinearLight(int samples, byte[] overWhite, byte[] overNothing)
    {
        Assert.Equal(overWhite, Pixel(Render(samples, new RenderColor(255, 255, 255, 255)), 2, 4));
        Assert.Equal(overNothing, Pixel(Render(samples, default), 2, 4));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(Render(samples, default), 1, 4));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void Supersampling_RefusesACountOfSamplesItDoesNotKnow(int samples)
    {
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(new Model());
        using PixelBuffer target = PixelBuffer.Allocate(4, 4, PixelFormat.Bgra8);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            renderer.Render(prepared, new ModelCamera(), target, new RenderOptions { Supersampling = samples })
        );
    }

    [Theory]
    [InlineData(2_000_000L, true, 1f, 1)]
    [InlineData(2_000_001L, true, 0.5f, 1)]
    [InlineData(2_000_001L, false, 1f, 2)]
    [InlineData(10L, false, 1f, 2)]
    public void Quality_HalvesResolutionOnlyForALargeModelInMotionAndSupersamplesAtRest(
        long triangles,
        bool moving,
        float scale,
        int samples
    )
    {
        RenderQuality quality = RenderQuality.For(triangles, moving);

        Assert.Equal(new RenderQuality(scale, samples), quality);
    }

    private static PixelBuffer Render(int samples, RenderColor background)
    {
        Vector3[] positions = [new(-2, -2, -1), new(-0.375f, -2, -1), new(-0.375f, 2, -1), new(-2, 2, -1)];
        var model = new Model
        {
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = positions,
                            Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
                            Material = 0,
                        },
                    ],
                },
            ],
            Materials = [new ModelMaterial { BaseColorFactor = new Vector4(1, 0, 0, 1) }],
            Nodes = [new ModelNode { Mesh = 0 }],
        };
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(model);
        PixelBuffer target = PixelBuffer.Allocate(8, 8, PixelFormat.Bgra8);
        renderer.Render(
            prepared,
            new ModelCamera
            {
                Position = Vector3.Zero,
                Target = -Vector3.UnitZ,
                VerticalFieldOfView = MathF.PI / 2,
            },
            target,
            new RenderOptions
            {
                Mode = RenderMode.Unlit,
                Background = background,
                Supersampling = samples,
            }
        );
        return target;
    }

    private static byte[] Pixel(PixelBuffer target, int x, int y)
    {
        ReadOnlySpan<byte> bgra = target.GetRow(0, y).Slice(x * 4, 4);
        byte[] pixel = [bgra[2], bgra[1], bgra[0], bgra[3]];
        target.Dispose();
        return pixel;
    }
}
