using System.Collections.Immutable;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

// The two new policies persist by name, and presets written before them load unchanged (A24, store part). In the
// VerificationHooks collection because Save is an atomic write.
[Collection("VerificationHooks")]
public sealed class PresetPolicyTests
{
    // Written by ExportPresetStore.Save before StripLocation and CopyrightOnly existed.
    private const string OlderFile =
        """{"presets":[{"name":"Keep","settings":{"options":{"kind":"jpeg","quality":85,"subsampling":"Y420"},"metadata":"Preserve","colorMode":"ConvertToSRgb","format":"jpeg"}},{"name":"Strip","settings":{"options":{"kind":"png","depth":"Bpc8","alpha":true},"metadata":"StripAll","colorMode":"KeepWorkingProfile","format":"png"}}]}""";

    [Fact]
    public void New_policies_round_trip()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"darkraise-preset-policy-{Guid.NewGuid():N}");
        string path = Path.Combine(dir, "export-presets.json");
        try
        {
            var presets = ImmutableArray.Create(
                Preset("No location", MetadataPolicy.StripLocation),
                Preset("Rights", MetadataPolicy.CopyrightOnly)
            );

            new ExportPresetStore(path).Save(presets);

            string json = File.ReadAllText(path);
            Assert.Contains("\"metadata\":\"StripLocation\"", json, StringComparison.Ordinal);
            Assert.Contains("\"metadata\":\"CopyrightOnly\"", json, StringComparison.Ordinal);
            Assert.Equal(presets, new ExportPresetStore(path).Load());

            File.WriteAllText(path, OlderFile);
            Assert.Equal(
                [
                    new ExportPreset(
                        "Keep",
                        new ExportSettings(
                            "jpeg",
                            new JpegOptions(85, ChromaSubsampling.Y420),
                            null,
                            MetadataPolicy.Preserve,
                            ExportColorMode.ConvertToSRgb
                        )
                    ),
                    new ExportPreset(
                        "Strip",
                        new ExportSettings(
                            "png",
                            new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                            null,
                            MetadataPolicy.StripAll,
                            ExportColorMode.KeepWorkingProfile
                        )
                    ),
                ],
                new ExportPresetStore(path).Load()
            );
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void A_preset_naming_an_unknown_policy_is_skipped_and_the_rest_load()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"darkraise-preset-policy-{Guid.NewGuid():N}");
        string path = Path.Combine(dir, "export-presets.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(
                path,
                OlderFile.Replace("\"metadata\":\"StripAll\"", "\"metadata\":\"Watermark\"", StringComparison.Ordinal)
            );

            ExportPreset only = Assert.Single(new ExportPresetStore(path).Load());

            Assert.Equal("Keep", only.Name);
            Assert.Equal(MetadataPolicy.Preserve, only.Settings.Metadata);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    private static ExportPreset Preset(string name, MetadataPolicy policy) =>
        new(
            name,
            new ExportSettings(
                "jpeg",
                new JpegOptions(85, ChromaSubsampling.Y420),
                null,
                policy,
                ExportColorMode.KeepWorkingProfile
            )
        );
}
