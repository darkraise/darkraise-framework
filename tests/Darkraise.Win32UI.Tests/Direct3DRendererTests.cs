namespace Darkraise.Win32UI.Tests;

using System.Numerics;
using Darkraise.Imaging.Testing;
using Darkraise.Models;
using Darkraise.Models.Rendering;
using Darkraise.Win32UI.Rendering;
using EnginePixels = Darkraise.Imaging.Pixels;

/// <summary>
/// The Direct3D 11 renderer on the WARP device (no GPU needed, the same output on every machine) against the software
/// renderer's image of the same scene, within the tolerance row <c>models/direct3d</c>.
/// </summary>
public sealed class Direct3DRendererTests
{
    public static TheoryData<string> Scenes => [.. ModelGoldenScenes.Names];

    public static TheoryData<string, RenderMode, bool> Modes =>
        new()
        {
            { "textured-floor", RenderMode.Unlit, false },
            { "materials", RenderMode.Wireframe, false },
            { "materials", RenderMode.ShadedWireframe, false },
            { "normal-map", RenderMode.Normals, false },
            { "textured-floor", RenderMode.UvChecker, false },
            { "materials", RenderMode.Shaded, true },
        };

    [Fact]
    public void TheTolerance_IsRegistered_AgainstTheSoftwareRenderer()
    {
        ToleranceSpec spec = VerificationAssets.Locate().Tolerances.For("models", "direct3d", BitDepth.Eight);
        Assert.Equal(ReferenceBasis.Self, spec.Basis);
        Assert.Equal(64, spec.MaxPerChannelDelta);
    }

    [Theory]
    [MemberData(nameof(Scenes))]
    public void AGoldenScene_DrawsAsTheSoftwareRendererDrawsIt(string name)
    {
        (Model model, ModelCamera camera, RenderColor background) = ModelGoldenScenes.Scene(name);
        AssertAgrees(name, model, camera, new RenderOptions { Background = background, Supersampling = 2 });
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void EachMode_AndTheGrid_DrawAsTheSoftwareRendererDrawsThem(string name, RenderMode mode, bool grid)
    {
        (Model model, ModelCamera camera, RenderColor background) = ModelGoldenScenes.Scene(name);
        using IPreparedModel bounds = new SoftwareRenderer().Prepare(model);
        var options = new RenderOptions
        {
            Background = background,
            Supersampling = 2,
            Mode = mode,
            Grid = grid ? FloorGrid.For(bounds.Bounds) : null,
        };
        AssertAgrees($"{name} {mode}{(grid ? " grid" : "")}", model, camera, options);
    }

    [Fact]
    public void APosedSkinnedModel_DrawsAsTheSoftwareRendererDrawsIt()
    {
        Model model = ModelReaderRegistry
            .CreateDefault()
            .ReadFile(
                VerificationAssets.Path(
                    Path.Combine("conformance", "gltf", "models", "RiggedFigure", "glTF-Binary", "RiggedFigure.glb")
                )
            );
        var local = new Matrix4x4[model.Nodes.Count];
        var pose = new Matrix4x4[model.Nodes.Count];
        ModelPose.Sample(model, model.Animations[0], model.Animations[0].Duration * 0.37f, local);
        ModelPose.World(model, local, pose);
        using IPreparedModel rest = new SoftwareRenderer().Prepare(model);
        ModelCamera camera = ModelCamera.Frame(rest.Bounds, (float)ModelGoldenScenes.Width / ModelGoldenScenes.Height);
        var options = new RenderOptions { Background = new RenderColor(32, 32, 40, 255), Supersampling = 2 };

        PixelBuffer expected = Draw(new SoftwareRenderer(), model, camera, options, pose: pose);
        using Direct3DRenderer renderer = Warp();
        AssertWithin("posed RiggedFigure", Draw(renderer, model, camera, options, pose: pose), expected);
    }

    [Fact]
    public void WithoutSupersampling_TheSceneStillAgrees()
    {
        (Model model, ModelCamera camera, RenderColor background) = ModelGoldenScenes.Scene("materials");
        AssertAgrees("materials 1x", model, camera, new RenderOptions { Background = background });
    }

    [Fact]
    public void AnEmptyModel_DrawsTheBackground()
    {
        (_, ModelCamera camera, _) = ModelGoldenScenes.Scene("materials");
        AssertAgrees("empty", new Model(), camera, new RenderOptions { Background = new RenderColor(40, 90, 160, 200) });
    }

    [Fact]
    public void OneRenderer_DrawsFramesOfDifferentSizes()
    {
        (Model model, ModelCamera camera, RenderColor background) = ModelGoldenScenes.Scene("materials");
        var options = new RenderOptions { Background = background, Supersampling = 2 };
        using Direct3DRenderer renderer = Warp();
        using IPreparedModel prepared = renderer.Prepare(model);
        foreach ((int width, int height) in new[] { (96, 72), (160, 120), (96, 72) })
        {
            PixelBuffer expected = Draw(new SoftwareRenderer(), model, camera, options, width, height);
            using var target = EnginePixels.PixelBuffer.Allocate(width, height, EnginePixels.PixelFormat.Bgra8);
            renderer.Render(prepared, camera, target, options);
            AssertWithin($"materials {width}x{height}", ModelGoldenScenes.Rgba(target), expected);
        }
    }

    [Fact]
    public void APreparedModel_HasTheSoftwareRenderersBoundsCountAndReport()
    {
        (Model model, _, _) = ModelGoldenScenes.Scene("alpha");
        using Direct3DRenderer renderer = Warp();
        using IPreparedModel direct3D = renderer.Prepare(model);
        using IPreparedModel software = new SoftwareRenderer().Prepare(model);
        Assert.Equal(software.Bounds, direct3D.Bounds);
        Assert.Equal(software.TriangleCount, direct3D.TriangleCount);
        Assert.Equal(software.Report.Notes.Count, direct3D.Report.Notes.Count);
    }

    [Fact]
    public void AModelPreparedByAnotherRenderer_IsRefused()
    {
        (Model model, ModelCamera camera, _) = ModelGoldenScenes.Scene("materials");
        using Direct3DRenderer renderer = Warp();
        using IPreparedModel software = new SoftwareRenderer().Prepare(model);
        using var target = EnginePixels.PixelBuffer.Allocate(8, 8, EnginePixels.PixelFormat.Bgra8);
        Assert.Throws<ArgumentException>(() => renderer.Render(software, camera, target, new RenderOptions()));
    }

    [Fact]
    public void TheDefault_IsDirect3DWhenADeviceCanBeCreated_AndTheSoftwareRendererElse()
    {
        using Direct3DRenderer warp = Warp();
        Assert.Same(warp, ModelRenderers.CreateDefault(() => warp));
        Assert.IsType<SoftwareRenderer>(ModelRenderers.CreateDefault(() => null));
    }

    private static Direct3DRenderer Warp() =>
        Direct3DRenderer.TryCreate(Direct3DDriver.Warp) ?? throw new InvalidOperationException("WARP has no device");

    private static void AssertAgrees(string label, Model model, ModelCamera camera, RenderOptions options)
    {
        PixelBuffer expected = Draw(new SoftwareRenderer(), model, camera, options);
        using Direct3DRenderer renderer = Warp();
        AssertWithin(label, Draw(renderer, model, camera, options), expected);
    }

    private static void AssertWithin(string label, PixelBuffer actual, PixelBuffer expected)
    {
        ImageDiffResult diff = ImageCompare.Diff(
            actual,
            expected,
            VerificationAssets.Locate().Tolerances.For("models", "direct3d", BitDepth.Eight),
            Path.Combine(Path.GetTempPath(), "darkraise-direct3d", label.Replace(' ', '-'))
        );
        Assert.True(
            diff.Pass,
            $"{label}: maxDelta={diff.MaxDelta} meanDelta={diff.MeanDelta:F3} ssim={diff.Ssim:F4} near {diff.WorstRegion}"
        );
    }

    private static PixelBuffer Draw(
        IModelRenderer renderer,
        Model model,
        ModelCamera camera,
        RenderOptions options,
        int width = ModelGoldenScenes.Width,
        int height = ModelGoldenScenes.Height,
        Matrix4x4[]? pose = null
    )
    {
        using IPreparedModel prepared = renderer.Prepare(model);
        if (pose is not null)
            prepared.Pose(pose);
        using var target = EnginePixels.PixelBuffer.Allocate(width, height, EnginePixels.PixelFormat.Bgra8);
        renderer.Render(prepared, camera, target, options);
        return ModelGoldenScenes.Rgba(target);
    }
}
