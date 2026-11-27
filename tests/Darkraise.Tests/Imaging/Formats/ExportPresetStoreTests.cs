using System.Collections.Immutable;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Transforms;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Preset persistence (doc 10 §Export pipeline): %APPDATA%\darkfoto\export-presets.json in production,
// but every test here points the store at a temp directory — never the real profile directory.
//
// In the VerificationHooks collection despite injecting no fault of its own. This class's Save() reaches
// AtomicFile.Replace, and VerificationHooks keeps ONE global hit counter per id.
//
// HISTORY, because this comment previously asserted the opposite: the shared "save.temp-write" id was
// called correct here, with "serializing the innocent bystander" as the fix. That was wrong, and measurably
// so — every bystander was serialized and AtomicSaveTests still failed intermittently with "No exception
// was thrown", because the remaining thief is the recovery store's AUTOSAVE TIMER, owned by an engine in a
// different collection, and no [Collection] attribute serializes a timer. AtomicFile now takes an
// AtomicWriteChannel, so this store writes on "preset.*" and can no longer touch a save-armed injection.
// The attribute is kept as belt and braces; the collision it was guarding against is gone.
[Collection("VerificationHooks")]
public sealed class ExportPresetStoreTests
{
    [Fact]
    public void SaveThenLoad_RoundTripsPresets()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-presets-{Guid.NewGuid():N}");
        string path = Path.Combine(dir, "export-presets.json");
        try
        {
            var store = new ExportPresetStore(path);
            var presets = ImmutableArray.Create(
                new ExportPreset(
                    "Web JPEG",
                    new ExportSettings(
                        "jpeg",
                        new JpegOptions(85, ChromaSubsampling.Y420),
                        new ResizeOnExport(ResizeAxis.LongEdge, 2048, ResampleFilter.Bicubic),
                        MetadataPolicy.StripAll,
                        ExportColorMode.ConvertToSRgb
                    )
                ),
                new ExportPreset(
                    "Archive PNG",
                    new ExportSettings(
                        "png",
                        new PngOptions(PixelDepthOption.Bpc16, Alpha: true),
                        Resize: null,
                        MetadataPolicy.Preserve,
                        ExportColorMode.KeepWorkingProfile
                    )
                )
            );

            store.Save(presets);
            var loaded = store.Load();

            // ImmutableArray<T>.Equals compares the underlying array by reference, not content, so the
            // freshly-deserialized array never equals the original even with identical elements —
            // compare element-wise instead.
            Assert.Equal(presets.AsEnumerable(), loaded.AsEnumerable());
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Load_MissingFile_ReturnsEmpty()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-presets-{Guid.NewGuid():N}", "export-presets.json");
        var store = new ExportPresetStore(path);

        Assert.Empty(store.Load());
    }

    [Fact]
    public void Load_GarbageBytes_ReturnsEmpty_WithoutThrowing()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-presets-{Guid.NewGuid():N}");
        string path = Path.Combine(dir, "export-presets.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(path, [0x00, 0x01, 0xFF, 0x7B, 0x22, 0xDE, 0xAD]); // not valid JSON
            var store = new ExportPresetStore(path);

            Assert.Empty(store.Load());
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Load_WellFormedJsonWrongShape_ReturnsEmpty_WithoutThrowing()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-presets-{Guid.NewGuid():N}");
        string path = Path.Combine(dir, "export-presets.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, """{"presets": 42}"""); // valid JSON, wrong type for Presets
            var store = new ExportPresetStore(path);

            Assert.Empty(store.Load());
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    // A format the options were not written for ("jpg", or none at all) is a corrupt file like any other.
    [Theory]
    [InlineData("""{"presets":[{"name":"x","settings":{"format":"jpg","options":{"kind":"jpeg","quality":85,"subsampling":"Y420"},"metadata":"StripAll","colorMode":"ConvertToSRgb"}}]}""")]
    [InlineData("""{"presets":[{"name":"x","settings":{"options":{"kind":"png","depth":"Bpc8","alpha":true},"metadata":"StripAll","colorMode":"ConvertToSRgb"}}]}""")]
    [InlineData("""{"presets":[{"name":"x","settings":{"format":"gif","options":{"kind":"png","depth":"Bpc16","alpha":true},"metadata":"StripAll","colorMode":"ConvertToSRgb"}}]}""")]
    public void Load_AFormatTheOptionsDoNotMatch_ReturnsEmpty_WithoutThrowing(string json)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-presets-{Guid.NewGuid():N}");
        string path = Path.Combine(dir, "export-presets.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, json);

            Assert.Empty(new ExportPresetStore(path).Load());
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Settings_RefuseAFormatTheOptionsAreNotFor()
    {
        var ex = Assert.Throws<ArgumentException>(() =>
            new ExportSettings("png", new JpegOptions(80, ChromaSubsampling.Y420), null, MetadataPolicy.StripAll, ExportColorMode.ConvertToSRgb)
        );
        Assert.Contains("jpeg", ex.Message, StringComparison.Ordinal);
    }

    // The shape ExportPresetStore wrote while ExportSettings.Format was the FileFormat enum: its names, not ids.
    private const string PresetsWithEnumNames = """
        {"presets":[
        {"name":"Web JPEG","settings":{"format":"Jpeg","options":{"kind":"jpeg","quality":85,"subsampling":"Y420"},"resize":{"axis":"LongEdge","value":2048,"filter":"Bicubic"},"metadata":"StripAll","colorMode":"ConvertToSRgb"}},
        {"name":"Archive PNG","settings":{"format":"Png","options":{"kind":"png","depth":"Bpc16","alpha":true},"metadata":"Preserve","colorMode":"KeepWorkingProfile"}},
        {"name":"Print TIFF","settings":{"format":"Tiff","options":{"kind":"tiff","compression":"Lzw","depth":"Bpc8"},"metadata":"Preserve","colorMode":"KeepWorkingProfile"}},
        {"name":"Lossless WebP","settings":{"format":"WebP","options":{"kind":"webp","lossless":true,"quality":90},"metadata":"StripAll","colorMode":"ConvertToSRgb"}},
        {"name":"Still GIF","settings":{"format":"Gif","options":{"kind":"gif","dither":true},"metadata":"StripAll","colorMode":"ConvertToSRgb"}}
        ]}
        """;

    [Fact]
    public void APresetFileWrittenBeforeTheIds_LoadsAndSavesEveryPreset()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-presets-{Guid.NewGuid():N}");
        string path = Path.Combine(dir, "export-presets.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, PresetsWithEnumNames);
            var store = new ExportPresetStore(path);

            var loaded = store.Load();

            Assert.Equal(["jpeg", "png", "tiff", "webp", "gif"], loaded.Select(p => p.Settings.Format));
            Assert.Equal(
                new FormatOptions[]
                {
                    new JpegOptions(85, ChromaSubsampling.Y420),
                    new PngOptions(PixelDepthOption.Bpc16, Alpha: true),
                    new TiffOptions(TiffCompression.Lzw, PixelDepthOption.Bpc8),
                    new WebPOptions(Lossless: true, Quality: 90),
                    new GifOptions(Dither: true),
                },
                loaded.Select(p => p.Settings.Options)
            );
            Assert.Equal(new ResizeOnExport(ResizeAxis.LongEdge, 2048, ResampleFilter.Bicubic), loaded[0].Settings.Resize);

            store.Save(loaded);
            string written = File.ReadAllText(path);
            var reloaded = store.Load();

            Assert.Equal(loaded.AsEnumerable(), reloaded.AsEnumerable());
            foreach (string id in new[] { "jpeg", "png", "tiff", "webp", "gif" })
                Assert.Contains($"\"format\":\"{id}\"", written, StringComparison.Ordinal);
            Assert.DoesNotContain("\"Jpeg\"", written, StringComparison.Ordinal);
            Assert.Equal(
                new ExportSettings("jpeg", new JpegOptions(85, ChromaSubsampling.Y420), null, MetadataPolicy.StripAll, ExportColorMode.ConvertToSRgb),
                new ExportSettings("JPEG", new JpegOptions(85, ChromaSubsampling.Y420), null, MetadataPolicy.StripAll, ExportColorMode.ConvertToSRgb)
            );
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }
}
