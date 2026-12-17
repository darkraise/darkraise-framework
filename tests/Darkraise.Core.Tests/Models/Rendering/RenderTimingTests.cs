using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rendering;

namespace Darkraise.Tests.Models.Rendering;

public sealed class RenderTimingTests
{
    // R35: 2,000,000 triangles at 1280×720 in 1/30 s, at the quality RenderQuality picks for them in motion.
    [Fact]
    [Trait("Category", "Timing")]
    public void Render_TwoMillionTrianglesAt720p_TakesAThirtiethOfASecond()
    {
        Assert.SkipWhen(
            typeof(SoftwareRenderer).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The frame budget is measured in Release: run tools/test.sh --project core -c Release Render_TwoMillion"
        );
        const int rings = 1000;
        const int segments = 1000;
        Model sphere = Sphere(rings, segments);
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(sphere);
        Assert.Equal(2L * rings * segments, prepared.TriangleCount);
        RenderQuality quality = RenderQuality.For(prepared.TriangleCount, cameraMoving: true);
        Assert.Equal(new RenderQuality(1, 1), quality);
        using PixelBuffer target = PixelBuffer.Allocate(1280, 720, PixelFormat.Bgra8);
        var options = new RenderOptions { Supersampling = quality.Supersampling };
        ModelCamera camera = ModelCamera.Frame(prepared.Bounds, 1280f / 720);

        var frames = new List<double>();
        for (int frame = 0; frame < 12; frame++)
        {
            var orbit = camera with
            {
                Position =
                    Vector3.Transform(camera.Position - camera.Target, Matrix4x4.CreateRotationY(frame * 0.05f)) + camera.Target,
            };
            long start = Stopwatch.GetTimestamp();
            renderer.Render(prepared, orbit, target, options);
            frames.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        double median = frames.Skip(2).Order().ElementAt(5);
        Assert.True(
            median <= 1000.0 / 30,
            $"median frame {median:F1} ms; frames {string.Join(", ", frames.Select(f => f.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)))}"
        );
    }

    private static Model Sphere(int rings, int segments)
    {
        var positions = new Vector3[(rings + 1) * (segments + 1)];
        var normals = new Vector3[positions.Length];
        for (int r = 0; r <= rings; r++)
        {
            float theta = MathF.PI * r / rings;
            for (int s = 0; s <= segments; s++)
            {
                float phi = 2 * MathF.PI * s / segments;
                var normal = new Vector3(MathF.Sin(theta) * MathF.Cos(phi), MathF.Cos(theta), MathF.Sin(theta) * MathF.Sin(phi));
                positions[(r * (segments + 1)) + s] = normal;
                normals[(r * (segments + 1)) + s] = normal;
            }
        }

        var indices = new uint[rings * segments * 6];
        int i = 0;
        for (int r = 0; r < rings; r++)
        for (int s = 0; s < segments; s++)
        {
            uint a = (uint)((r * (segments + 1)) + s);
            uint b = a + (uint)segments + 1;
            (indices[i], indices[i + 1], indices[i + 2]) = (a, a + 1, b);
            (indices[i + 3], indices[i + 4], indices[i + 5]) = (a + 1, b + 1, b);
            i += 6;
        }

        return new Model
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
                            Normals = normals,
                            Indices = indices,
                            Material = 0,
                        },
                    ],
                },
            ],
            Materials =
            [
                new ModelMaterial
                {
                    BaseColorFactor = new Vector4(0.8f, 0.6f, 0.4f, 1),
                    MetallicFactor = 0,
                    RoughnessFactor = 0.5f,
                },
            ],
            Nodes = [new ModelNode { Mesh = 0 }],
        };
    }
}
