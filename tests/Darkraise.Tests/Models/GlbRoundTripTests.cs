using System.Text.Json;
using Darkraise.Imaging.Testing;
using Darkraise.Models;
using Darkraise.Models.Gltf;
using Xunit;

namespace Darkraise.Tests.Models;

/// <summary>
/// Every model of the glTF and FBX conformance sets and of the model fixtures, written as GLB and read back, equals its
/// source within <see cref="ModelRoundTrip"/>'s tolerance (R56). With <c>DARKRAISE_GLB_EXPORT_DIR</c> set, each written
/// file is kept there for <c>tools/assets/glb_validate.py</c>.
/// </summary>
public sealed class GlbRoundTripTests
{
    public static TheoryData<string> Files
    {
        get
        {
            string conformance = VerificationAssets.Path("conformance");
            string fixtures = VerificationAssets.Path("fixtures");
            using JsonDocument gltf = JsonDocument.Parse(File.ReadAllText(Path.Combine(conformance, "gltf", "expected.json")));
            IEnumerable<string> files = gltf
                .RootElement.GetProperty("cases")
                .EnumerateArray()
                .Where(c => c.GetProperty("outcome").GetString() == "load")
                .Select(c => Path.Combine("conformance", "gltf", c.GetProperty("file").GetString()!));
            string[] patterns = ["*.fbx", "*.glb", "*.gltf", "*.obj"];
            files = files
                .Concat(
                    patterns
                        .SelectMany(pattern =>
                            Directory.EnumerateFiles(Path.Combine(conformance, "fbx"), pattern, SearchOption.AllDirectories)
                        )
                        .Select(path => Path.GetRelativePath(VerificationAssets.Path("."), path))
                )
                .Concat(
                    patterns
                        .SelectMany(pattern => Directory.EnumerateFiles(fixtures, pattern, SearchOption.AllDirectories))
                        .Select(path => Path.GetRelativePath(VerificationAssets.Path("."), path))
                );
            return [.. files.Select(file => file.Replace('\\', '/')).Order(StringComparer.Ordinal)];
        }
    }

    [Fact]
    public void The_cases_cover_every_reader_skins_clips_and_images()
    {
        string[] files = [.. Files.Select(row => row.Data)];
        Assert.Contains(files, file => file.EndsWith(".fbx", StringComparison.Ordinal));
        Assert.Contains(files, file => file.EndsWith(".obj", StringComparison.Ordinal));
        Assert.Contains(files, file => file.EndsWith(".glb", StringComparison.Ordinal));
        Assert.Contains("conformance/fbx/blender/skinned/skinned.fbx", files);
        Assert.Contains("conformance/fbx/generated/animation.fbx", files);
        Assert.Contains("conformance/fbx/blender/textured-external/textured-external.fbx", files);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void A_model_reads_back_as_it_was_written(string file)
    {
        Model source = ModelReaderRegistry.CreateDefault().ReadFile(VerificationAssets.Path(file));

        (Model readBack, GlbWriteResult result, byte[] glb) = ModelRoundTrip.Run(source);
        if (Environment.GetEnvironmentVariable("DARKRAISE_GLB_EXPORT_DIR") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, file.Replace('/', '_') + ".glb"), glb);
        }

        Assert.True(
            result.Notes.All(note =>
                note.Kind
                    is GlbWriteNoteKind.ConvertedImage
                        or GlbWriteNoteKind.LeftOutPrimitive
                        or GlbWriteNoteKind.LeftOutAnimation
            ),
            string.Join("\n", result.Notes)
        );
        List<string> differences = ModelRoundTrip.Differences(ModelRoundTrip.Expected(source), readBack);
        Assert.True(differences.Count == 0, string.Join("\n", differences.Take(20)));
        Assert.DoesNotContain(readBack.Report.Notes, note => note.Kind == ModelLoadNoteKind.IgnoredExtension);
    }
}
