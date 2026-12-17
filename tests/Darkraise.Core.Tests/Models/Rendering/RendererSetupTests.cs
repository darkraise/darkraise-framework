using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rendering;

namespace Darkraise.Tests.Models.Rendering;

public sealed class RendererSetupTests
{
    [Fact]
    public void Frame_PutsEveryCornerOfTheBoundsInsideTheViewAndDepthRange()
    {
        var bounds = new ModelBounds(new Vector3(-3, 1, 2), new Vector3(5, 4, 9));
        const float aspect = 16f / 9;

        ModelCamera camera = ModelCamera.Frame(bounds, aspect);

        Matrix4x4 viewProjection = camera.View * camera.Projection(aspect);
        Vector4 centre = Vector4.Transform(new Vector4(bounds.Center, 1), viewProjection);
        Assert.Equal(0, centre.X / centre.W, 1e-4f);
        Assert.Equal(0, centre.Y / centre.W, 1e-4f);
        foreach (Vector3 corner in bounds.Corners())
        {
            Vector4 clip = Vector4.Transform(new Vector4(corner, 1), viewProjection);
            Vector3 ndc = new Vector3(clip.X, clip.Y, clip.Z) / clip.W;
            Assert.InRange(ndc.X, -1f, 1f);
            Assert.InRange(ndc.Y, -1f, 1f);
            Assert.InRange(ndc.Z, 0f, 1f);
        }
    }

    [Fact]
    public void Bounds_UnionAndTransformCoverEveryCorner()
    {
        Assert.True(ModelBounds.Empty.IsEmpty);
        ModelBounds union = ModelBounds.Empty.Include(new Vector3(1, 2, 3)).Include(new Vector3(-1, 5, 0));
        Assert.Equal(new ModelBounds(new Vector3(-1, 2, 0), new Vector3(1, 5, 3)), union);

        ModelBounds moved = union.Transform(Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(10, 0, 0));

        Assert.Equal(5, moved.Min.X, 1e-5f);
        Assert.Equal(8, moved.Max.X, 1e-5f);
        Assert.Equal(-1, moved.Min.Y, 1e-5f);
        Assert.Equal(1, moved.Max.Y, 1e-5f);
    }

    [Fact]
    public void Prepare_DrawsEachMeshOncePerNodeOfTheSceneInWorldSpace()
    {
        var model = new Model
        {
            Meshes = [Triangle()],
            Nodes =
            [
                new ModelNode { Children = [1], LocalTransform = Matrix4x4.CreateTranslation(10, 0, 0) },
                new ModelNode
                {
                    Parent = 0,
                    Mesh = 0,
                    LocalTransform = Matrix4x4.CreateScale(2),
                },
                new ModelNode { Mesh = 0, LocalTransform = Matrix4x4.CreateTranslation(0, -5, 0) },
                new ModelNode { Mesh = 0, LocalTransform = Matrix4x4.CreateTranslation(0, 0, 100) },
            ],
            SceneRoots = [0, 2],
        };

        using IPreparedModel prepared = new SoftwareRenderer().Prepare(model);

        Assert.Equal(2, prepared.TriangleCount);
        Assert.Equal(new ModelBounds(new Vector3(0, -5, 0), new Vector3(12, 2, 0)), prepared.Bounds);
    }

    [Fact]
    public void Prepare_DrawsEveryParentlessNodeWhenTheModelNamesNoScene()
    {
        var model = new Model
        {
            Meshes = [Triangle()],
            Nodes =
            [
                new ModelNode { Mesh = 0 },
                new ModelNode { Mesh = 0, LocalTransform = Matrix4x4.CreateTranslation(0, 0, 3) },
            ],
        };

        using IPreparedModel prepared = new SoftwareRenderer().Prepare(model);

        Assert.Equal(2, prepared.TriangleCount);
        Assert.Equal(3, prepared.Bounds.Max.Z);
    }

    [Fact]
    public void Render_FillsAnEmptySceneWithTheBackgroundInSrgbBgra()
    {
        using IPreparedModel prepared = new SoftwareRenderer().Prepare(new Model());
        using PixelBuffer target = PixelBuffer.Allocate(4, 3, PixelFormat.Bgra8);

        new SoftwareRenderer().Render(
            prepared,
            ModelCamera.Frame(prepared.Bounds, 4f / 3),
            target,
            new RenderOptions { Background = new RenderColor(10, 20, 30, 255) }
        );

        for (int y = 0; y < 3; y++)
            Assert.Equal(
                Enumerable.Repeat(new byte[] { 30, 20, 10, 255 }, 4).SelectMany(pixel => pixel),
                target.GetRow(0, y).ToArray()
            );
    }

    [Fact]
    public void Render_RefusesATargetThatIsNotBgra8()
    {
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(new Model());
        using PixelBuffer target = PixelBuffer.Allocate(4, 3, PixelFormat.Rgba8);

        Assert.Throws<ArgumentException>(() =>
            renderer.Render(prepared, ModelCamera.Frame(prepared.Bounds, 1), target, new RenderOptions())
        );
    }

    private static ModelMesh Triangle() =>
        new()
        {
            Primitives =
            [
                new MeshPrimitive
                {
                    Positions = new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY },
                    Indices = new uint[] { 0, 1, 2 },
                },
            ],
        };
}
