using Darkraise.Imaging;
using Darkraise.Models;
using static Darkraise.Tests.Models.GltfTestFiles;

namespace Darkraise.Tests.Models;

public sealed class GltfReportTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 16];

    [Fact]
    public void Read_RefusesAnUnsupportedRequiredExtensionByName()
    {
        var exception = Assert.Throws<UnsupportedModelExtensionException>(() =>
            Read(
                Json(
                    """
                    {
                      "asset": { "version": "2.0" },
                      "extensionsUsed": [ "KHR_draco_mesh_compression" ],
                      "extensionsRequired": [ "KHR_draco_mesh_compression" ]
                    }
                    """
                )
            )
        );

        Assert.Equal("KHR_draco_mesh_compression", exception.Extension);
        Assert.Contains("KHR_draco_mesh_compression", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_AcceptsMeshQuantizationAsARequiredExtension()
    {
        Model model = Read(
            Json(
                """
                {
                  "asset": { "version": "2.0" },
                  "extensionsUsed": [ "KHR_mesh_quantization" ],
                  "extensionsRequired": [ "KHR_mesh_quantization" ]
                }
                """
            )
        );

        Assert.Empty(model.Report.Notes);
    }

    [Fact]
    public void Read_ListsEachUnsupportedOptionalExtensionInTheReport()
    {
        Model model = Read(
            Json(
                """
                {
                  "asset": { "version": "2.0" },
                  "extensionsUsed": [ "KHR_materials_specular", "KHR_lights_punctual" ]
                }
                """
            )
        );

        Assert.Equal(
            [ModelLoadNoteKind.IgnoredExtension, ModelLoadNoteKind.IgnoredExtension],
            model.Report.Notes.Select(note => note.Kind)
        );
        Assert.Contains("KHR_materials_specular", model.Report.Notes[0].Message, StringComparison.Ordinal);
        Assert.Contains("KHR_lights_punctual", model.Report.Notes[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_ReportsCameras_ButLoadsMorphTargetsSkinsAndClips()
    {
        Model model = Read(
            OnePrimitive(
                Floats(0, 0, 0, 1, 0, 0, 0, 1, 0),
                """
                "meshes": [ { "primitives": [
                  { "attributes": { "POSITION": 0 }, "targets": [ { "POSITION": 0 } ] },
                  { "attributes": { "POSITION": 0 }, "targets": [ { "POSITION": 0 } ] }
                ] } ],
                "accessors": [ { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" } ],
                "bufferViews": [ { "buffer": 0, "byteLength": 36 } ],
                "skins": [ { "joints": [ 0 ] } ],
                "animations": [ { "channels": [], "samplers": [] } ],
                "cameras": [ { "type": "perspective", "perspective": { "yfov": 1, "znear": 0.1 } } ]
                """
            )
        );

        Assert.Equal(
            [ModelLoadNoteKind.SkippedCamera],
            model.Report.Notes.Select(note => note.Kind)
        );
        Assert.Equal(2, model.Meshes[0].Primitives.Count);
        Assert.Equal(1, model.Meshes[0].TargetCount);
        Assert.Equal(3, model.Meshes[0].Primitives[1].Targets[0].PositionDeltas.Length);
        Assert.Single(model.Skins);
        Assert.Single(model.Animations);
    }

    [Fact]
    public void Read_TakesAnImagesTypeFromItsBytesAndReportsOneThatIsNeitherPngNorJpeg()
    {
        byte[] webp = "RIFF\0\0\0\0WEBP"u8.ToArray();
        Model model = Read(
            Json(
                $$"""
                {
                  "asset": { "version": "2.0" },
                  "images": [
                    { "uri": "{{DataUri(Png)}}" },
                    { "uri": "data:image/png;base64,{{Convert.ToBase64String(Jpeg)}}" },
                    { "uri": "data:image/webp;base64,{{Convert.ToBase64String(webp)}}" }
                  ]
                }
                """
            )
        );

        Assert.Equal(["image/png", "image/jpeg", "image/webp"], model.Images.Select(image => image.MimeType));
        Assert.Equal(Jpeg, model.Images[1].Data.ToArray());
        ModelLoadNote note = Assert.Single(model.Report.Notes);
        Assert.Equal(ModelLoadNoteKind.UnsupportedImage, note.Kind);
        Assert.Contains("image/webp", note.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData("3.0")]
    public void Read_RefusesAVersionOtherThanTwo(string version)
    {
        Assert.Throws<UnsupportedFormatException>(() => Read(Json($$"""{ "asset": { "version": "{{version}}" } }""")));
    }
}
