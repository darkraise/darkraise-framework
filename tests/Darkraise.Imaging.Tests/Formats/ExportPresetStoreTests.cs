using System.Collections.Immutable;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Formats.Wic;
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
                        FileFormat.Jpeg,
                        new JpegOptions(85, ChromaSubsampling.Y420),
                        new ResizeOnExport(ResizeAxis.LongEdge, 2048, ResampleFilter.Bicubic),
                        MetadataPolicy.StripAll,
                        ExportColorMode.ConvertToSRgb
                    )
                ),
                new ExportPreset(
                    "Archive PNG",
                    new ExportSettings(
                        FileFormat.Png,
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
}
