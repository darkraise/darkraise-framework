using Darkraise.Imaging.Testing;
using Darkraise.Models;
using Darkraise.Models.Rendering;
using Xunit;
using EnginePixels = Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Models;

/// <summary>
/// The software renderer's images of procedural scenes against the references of <c>golden/models</c>: lighting and
/// sRGB output, perspective-correct mip-filtered texturing, alpha cutout and blend over a transparent background,
/// and normal maps. <c>DARKRAISE_MODEL_GOLDENS=record</c> rewrites the references in the source tree.
/// </summary>
public sealed class RenderGoldenTests
{
    private const string RecordVariable = "DARKRAISE_MODEL_GOLDENS";

    public static TheoryData<string> Scenes => [.. ModelGoldenScenes.Names];

    [Fact]
    public void The_goldens_are_registered()
    {
        var assets = VerificationAssets.Locate();
        Assert.Contains(assets.Register.Assets, asset => asset.Id == "golden.models" && asset.PathGlob == "golden/models/**");
        Assert.Equal(ReferenceBasis.Self, assets.Tolerances.For("models", "software", BitDepth.Eight).Basis);
    }

    [Theory]
    [MemberData(nameof(Scenes))]
    public void A_scene_renders_as_its_reference(string name)
    {
        (Model model, ModelCamera camera, RenderColor background) = ModelGoldenScenes.Scene(name);
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(model);
        Assert.Empty(prepared.Report.Notes);
        using var target = EnginePixels.PixelBuffer.Allocate(
            ModelGoldenScenes.Width,
            ModelGoldenScenes.Height,
            EnginePixels.PixelFormat.Bgra8
        );
        renderer.Render(prepared, camera, target, new RenderOptions { Background = background, Supersampling = 2 });
        PixelBuffer actual = ModelGoldenScenes.Rgba(target);

        var assets = VerificationAssets.Locate();
        string path = Path.Combine(assets.Root, "golden", "models", $"{name}.ref.png");
        if (Environment.GetEnvironmentVariable(RecordVariable) == "record")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Png.Encode(actual, path);
        }

        Assert.True(File.Exists(path), $"{path} is missing: run with {RecordVariable}=record to write it.");
        ImageDiffResult diff = ImageCompare.Diff(
            actual,
            Png.Decode(path),
            assets.Tolerances.For("models", "software", BitDepth.Eight)
        );
        Assert.True(
            diff.Pass,
            $"{name}: maxDelta={diff.MaxDelta} meanDelta={diff.MeanDelta:F3} ssim={diff.Ssim:F4} near {diff.WorstRegion}"
        );
    }
}
