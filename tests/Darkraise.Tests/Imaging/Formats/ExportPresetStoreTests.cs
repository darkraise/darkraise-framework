using System.Collections.Immutable;
using System.Security.Cryptography;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Testing;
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
    // Written by the build before Export gained its nine newer formats: the names in it do not change.
    private const string FilePresetsOfFiveFormats = """
        {"presets":[
        {"name":"Web JPEG","settings":{"options":{"kind":"jpeg","quality":82,"subsampling":"Y422"},"resize":{"axis":"LongEdge","value":2048,"filter":"Bicubic"},"metadata":"StripLocation","colorMode":"ConvertToSRgb","format":"jpeg"}},
        {"name":"Deep PNG","settings":{"options":{"kind":"png","depth":"Bpc16","alpha":false},"metadata":"Preserve","colorMode":"KeepWorkingProfile","format":"png"}},
        {"name":"Archive TIFF","settings":{"options":{"kind":"tiff","compression":"Zip","depth":"Bpc16"},"metadata":"Preserve","colorMode":"KeepWorkingProfile","format":"tiff"}},
        {"name":"Half WebP","settings":{"options":{"kind":"webp","lossless":true,"quality":75},"resize":{"axis":"Percent","value":50,"filter":"Lanczos3"},"metadata":"CopyrightOnly","colorMode":"ConvertToSRgb","format":"webp"}},
        {"name":"GIF","settings":{"options":{"kind":"gif","dither":true},"resize":{"axis":"Width","value":640,"filter":"Nearest"},"metadata":"StripAll","colorMode":"ConvertToSRgb","format":"gif"}}
        ]}
        """;

    [Fact]
    public void A_file_of_the_five_first_formats_loads_unchanged()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-presets-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, FilePresetsOfFiveFormats);

            var presets = new ExportPresetStore(path).Load();

            var srgb = ExportColorMode.ConvertToSRgb;
            var kept = ExportColorMode.KeepWorkingProfile;
            var half = new ResizeOnExport(ResizeAxis.Percent, 50, ResampleFilter.Lanczos3);
            var small = new ResizeOnExport(ResizeAxis.Width, 640, ResampleFilter.Nearest);
            var web = new ResizeOnExport(ResizeAxis.LongEdge, 2048, ResampleFilter.Bicubic);
            Assert.Equal(
                [
                    new(
                        "Web JPEG",
                        new("jpeg", new JpegOptions(82, ChromaSubsampling.Y422), web, MetadataPolicy.StripLocation, srgb)
                    ),
                    new(
                        "Deep PNG",
                        new("png", new PngOptions(PixelDepthOption.Bpc16, false), null, MetadataPolicy.Preserve, kept)
                    ),
                    new(
                        "Archive TIFF",
                        new(
                            "tiff",
                            new TiffOptions(TiffCompression.Zip, PixelDepthOption.Bpc16),
                            null,
                            MetadataPolicy.Preserve,
                            kept
                        )
                    ),
                    new("Half WebP", new("webp", new WebPOptions(true, 75), half, MetadataPolicy.CopyrightOnly, srgb)),
                    new("GIF", new("gif", new GifOptions(true), small, MetadataPolicy.StripAll, srgb)),
                ],
                presets
            );
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Presets_of_the_nine_newer_formats_round_trip()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-presets-{Guid.NewGuid():N}.json");
        FormatOptions[] options =
        [
            new BmpOptions(false),
            new TgaOptions(true, true),
            new PnmOptions(PixelDepthOption.Bpc16, true),
            new QoiOptions(false),
            new IcoOptions(IcoSizes.S16 | IcoSizes.S256),
            new AvifOptions(true, 61, PixelDepthOption.Bpc16),
            new HeicOptions(52, PixelDepthOption.Bpc16),
            new JpegXlOptions(false, 1.5, PixelDepthOption.Bpc16),
            new Jpeg2000Options(false, 12.5, PixelDepthOption.Bpc16),
        ];
        ImmutableArray<ExportPreset> presets =
        [
            .. options.Select(o => new ExportPreset(
                o.GetType().Name,
                new ExportSettings(
                    ExportSettings.FormatIdOf(o),
                    o,
                    null,
                    MetadataPolicy.Preserve,
                    ExportColorMode.KeepWorkingProfile
                )
            )),
        ];
        try
        {
            new ExportPresetStore(path).Save(presets);

            Assert.Equal(presets, new ExportPresetStore(path).Load());
        }
        finally
        {
            File.Delete(path);
        }
    }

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
    [InlineData(
        """{"presets":[{"name":"x","settings":{"format":"jpg","options":{"kind":"jpeg","quality":85,"subsampling":"Y420"},"metadata":"StripAll","colorMode":"ConvertToSRgb"}}]}"""
    )]
    [InlineData(
        """{"presets":[{"name":"x","settings":{"options":{"kind":"png","depth":"Bpc8","alpha":true},"metadata":"StripAll","colorMode":"ConvertToSRgb"}}]}"""
    )]
    [InlineData(
        """{"presets":[{"name":"x","settings":{"format":"gif","options":{"kind":"png","depth":"Bpc16","alpha":true},"metadata":"StripAll","colorMode":"ConvertToSRgb"}}]}"""
    )]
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
            new ExportSettings(
                "png",
                new JpegOptions(80, ChromaSubsampling.Y420),
                null,
                MetadataPolicy.StripAll,
                ExportColorMode.ConvertToSRgb
            )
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
                new ExportSettings(
                    "jpeg",
                    new JpegOptions(85, ChromaSubsampling.Y420),
                    null,
                    MetadataPolicy.StripAll,
                    ExportColorMode.ConvertToSRgb
                ),
                new ExportSettings(
                    "JPEG",
                    new JpegOptions(85, ChromaSubsampling.Y420),
                    null,
                    MetadataPolicy.StripAll,
                    ExportColorMode.ConvertToSRgb
                )
            );
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    // The bytes each filter's resize exports. Moving the kernels onto the shared table changed none of them; keeping an
    // opaque picture's border opaque changed all but Nearest.
    private static readonly (string Filter, string Sha256)[] PinnedResizes =
    [
        ("Nearest", "73b028f2d479cf143ab4c6ac54b151299c74e4c7554ca44200420219ee984c7f"),
        ("Bilinear", "8784762dd82edbcdb888093eb138995219a033ec2d298b4bd1e77d305daa1d11"),
        ("Bicubic", "43fe1cac5e81cb5c46b9651f06916dcf177090e7664131ecddda5f50a54d2509"),
        ("Lanczos3", "e73b294f88e6ed25c7a84f6d8055879e932fbaccc32b78b08fe5ca36d214d92a"),
    ];

    // Lanczos3 is the one kernel that calls the platform's sine, whose last bit differs between C runtimes and moves
    // a rounded sample: its hash holds on Linux, where it was recorded. Windows pins its own Lanczos3 export
    // (ExportGoldens.json, png8-lanczos-long-edge-100).
    private static bool PinHolds(string filter) => filter != "Lanczos3" || OperatingSystem.IsLinux();

    private static string PresetNaming(string filter) =>
        $$$"""{"presets":[{"name":"resized","settings":{"format":"png","options":{"kind":"png","depth":"Bpc8","alpha":true},"resize":{"axis":"LongEdge","value":40,"filter":"{{{filter}}}"},"metadata":"StripAll","colorMode":"KeepWorkingProfile"}}]}""";

    [Fact]
    public async Task Filters_round_trip_by_name()
    {
        var ct = TestContext.Current.CancellationToken;
        using var dir = new PresetDir();
        var store = new ExportPresetStore(dir.Presets);
        var service = new ExportService(TestEngines.Registry, new ColorEngine(), TestEngines.Text);
        var revision = ExportBaselineTests.Patterned();
        var expected = new List<string>();
        var actual = new List<string>();
        var exports = new HashSet<string>();
        try
        {
            foreach (var (filter, sha256) in PinnedResizes)
            {
                File.WriteAllText(dir.Presets, PresetNaming(filter));
                var preset = Assert.Single(store.Load());
                Assert.Equal(
                    new ResizeOnExport(ResizeAxis.LongEdge, 40, Enum.Parse<ResampleFilter>(filter)),
                    preset.Settings.Resize
                );
                string path = Path.Combine(dir.Dir, $"{filter}.png");
                await service.ExportAsync(revision, path, preset.Settings, null, ct);
                string exported = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(path, ct)));
                exports.Add(exported);
                if (!PinHolds(filter))
                    continue;
                expected.Add($"{filter} {sha256}");
                actual.Add($"{filter} {exported}");
            }
        }
        finally
        {
            revision.Release();
        }
        Assert.Equal(expected, actual);
        Assert.Equal(PinnedResizes.Length, exports.Count);

        foreach (var filter in new[] { ResampleFilter.Box, ResampleFilter.Mitchell })
        {
            var preset = new ExportPreset(
                filter.ToString(),
                new ExportSettings(
                    "png",
                    new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                    new ResizeOnExport(ResizeAxis.LongEdge, 40, filter),
                    MetadataPolicy.StripAll,
                    ExportColorMode.KeepWorkingProfile
                )
            );
            store.Save([preset]);
            Assert.Contains($"\"filter\":\"{filter}\"", File.ReadAllText(dir.Presets), StringComparison.Ordinal);
            Assert.Equal(preset, Assert.Single(store.Load()));
        }
    }

    private const string ReadableA =
        """{"name":"a","settings":{"format":"png","options":{"kind":"png","depth":"Bpc8","alpha":true},"metadata":"StripAll","colorMode":"ConvertToSRgb"}}""";
    private const string ReadableB =
        """{"name":"b","settings":{"format":"jpeg","options":{"kind":"jpeg","quality":85,"subsampling":"Y420"},"metadata":"StripAll","colorMode":"ConvertToSRgb"}}""";

    private static readonly ExportPreset PresetA = new(
        "a",
        new ExportSettings(
            "png",
            new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
            null,
            MetadataPolicy.StripAll,
            ExportColorMode.ConvertToSRgb
        )
    );
    private static readonly ExportPreset PresetB = new(
        "b",
        new ExportSettings(
            "jpeg",
            new JpegOptions(85, ChromaSubsampling.Y420),
            null,
            MetadataPolicy.StripAll,
            ExportColorMode.ConvertToSRgb
        )
    );
    private static readonly ExportPreset PresetC = new(
        "c",
        new ExportSettings("gif", new GifOptions(Dither: true), null, MetadataPolicy.StripAll, ExportColorMode.ConvertToSRgb)
    );

    private static readonly string WholeFile = $$"""{"presets":[{{ReadableA}},{{ReadableB}}]}""";

    private static readonly string MixedFile = $$$"""
        {"presets":[
        {{{ReadableA}}},
        {"name":"unknown format","settings":{"format":"bogus","options":{"kind":"png","depth":"Bpc8","alpha":true},"metadata":"StripAll","colorMode":"ConvertToSRgb"}},
        {"name":"mismatch","settings":{"format":"gif","options":{"kind":"png","depth":"Bpc8","alpha":true},"metadata":"StripAll","colorMode":"ConvertToSRgb"}},
        42,
        {"name":"unknown kind","settings":{"format":"png","options":{"kind":"bogus","depth":"Bpc8"},"metadata":"StripAll","colorMode":"ConvertToSRgb"}},
        {"name":"no kind","settings":{"format":"png","options":{"depth":"Bpc8","alpha":true},"metadata":"StripAll","colorMode":"ConvertToSRgb"}},
        {"name":"null settings","settings":null},
        {"settings":{"format":"png","options":{"kind":"png","depth":"Bpc8","alpha":true},"metadata":"StripAll","colorMode":"ConvertToSRgb"}},
        null,
        {{{ReadableB}}}
        ]}
        """;

    private sealed class PresetDir : IDisposable
    {
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-presets-{Guid.NewGuid():N}");

        public PresetDir() => Directory.CreateDirectory(Dir);

        public string Presets => Path.Combine(Dir, "export-presets.json");

        public string Backup => Presets + ".bak";

        public void Dispose()
        {
            if (Directory.Exists(Dir))
                Directory.Delete(Dir, recursive: true);
        }
    }

    [Fact]
    public void Load_skips_unreadable_entries_and_keeps_the_rest()
    {
        using var dir = new PresetDir();
        File.WriteAllText(dir.Presets, MixedFile);

        var loaded = new ExportPresetStore(dir.Presets).Load();

        Assert.Equal([PresetA, PresetB], loaded.AsEnumerable());
    }

    [Theory]
    [InlineData("read in part")]
    [InlineData("locked when loaded")]
    [InlineData("changed after a whole read")]
    [InlineData("never loaded")]
    public void Save_backs_up_a_file_it_did_not_read_whole(string history)
    {
        using var dir = new PresetDir();
        File.WriteAllText(dir.Presets, history == "read in part" ? MixedFile : WholeFile);
        File.WriteAllText(dir.Backup, "an older backup");
        var store = new ExportPresetStore(dir.Presets);
        switch (history)
        {
            case "read in part":
                store.Load();
                break;
            case "locked when loaded":
                using (new FileStream(dir.Presets, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Assert.Empty(store.Load());
                break;
            case "changed after a whole read":
                Assert.Equal(2, store.Load().Length);
                File.WriteAllText(dir.Presets, $$"""{"presets":[{{ReadableB}}]}""");
                break;
        }
        byte[] before = File.ReadAllBytes(dir.Presets);

        store.Save([PresetC]);

        Assert.Equal(before, File.ReadAllBytes(dir.Backup));
        Assert.Equal([PresetC], new ExportPresetStore(dir.Presets).Load().AsEnumerable());
    }

    [Fact]
    public void Save_writes_no_backup_after_a_whole_read_or_with_no_file()
    {
        using var read = new PresetDir();
        File.WriteAllText(read.Presets, WholeFile);
        var store = new ExportPresetStore(read.Presets);
        Assert.Equal(2, store.Load().Length);
        store.Save([PresetC]);
        Assert.False(File.Exists(read.Backup));

        using var empty = new PresetDir();
        new ExportPresetStore(empty.Presets).Save([PresetC]);
        Assert.False(File.Exists(empty.Backup));
    }

    [Fact]
    public void A_second_save_keeps_the_first_backup()
    {
        using var dir = new PresetDir();
        File.WriteAllText(dir.Presets, MixedFile);
        byte[] original = File.ReadAllBytes(dir.Presets);
        var store = new ExportPresetStore(dir.Presets);
        store.Load();
        store.Save([PresetC]);
        store.Save([PresetA]);
        Assert.Equal(original, File.ReadAllBytes(dir.Backup));

        using var empty = new PresetDir();
        var fresh = new ExportPresetStore(empty.Presets);
        fresh.Save([PresetC]);
        fresh.Save([PresetA]);
        Assert.False(File.Exists(empty.Backup));
    }

    [Fact]
    public void A_save_that_cannot_read_the_file_leaves_both_files_unchanged()
    {
        using var dir = new PresetDir();
        File.WriteAllText(dir.Presets, MixedFile);
        File.WriteAllText(dir.Backup, "an older backup");
        byte[] presetsBefore = File.ReadAllBytes(dir.Presets);
        byte[] backupBefore = File.ReadAllBytes(dir.Backup);
        var store = new ExportPresetStore(dir.Presets);
        store.Load();

        using (new FileStream(dir.Presets, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Throws<FileInUseException>(() => store.Save([PresetC]));

        Assert.Equal(presetsBefore, File.ReadAllBytes(dir.Presets));
        Assert.Equal(backupBefore, File.ReadAllBytes(dir.Backup));
    }

    [Fact]
    public void A_failed_backup_leaves_both_files_unchanged()
    {
        using var dir = new PresetDir();
        File.WriteAllText(dir.Presets, MixedFile);
        File.WriteAllText(dir.Backup, "an older backup");
        byte[] presetsBefore = File.ReadAllBytes(dir.Presets);
        byte[] backupBefore = File.ReadAllBytes(dir.Backup);
        var store = new ExportPresetStore(dir.Presets);
        store.Load();
        VerificationHooks.ResetForTests(
            new Dictionary<string, string?>
            {
                ["DARKRAISE_IMAGING_FAULT"] = $"preset-backup.temp-write={IoErrors.DiskFullError}:1",
            }
        );
        try
        {
            Assert.Throws<DiskFullException>(() => store.Save([PresetC]));
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
        }

        Assert.Equal(presetsBefore, File.ReadAllBytes(dir.Presets));
        Assert.Equal(backupBefore, File.ReadAllBytes(dir.Backup));
    }

    private static readonly byte[] Utf8ByteOrderMark = [0xEF, 0xBB, 0xBF];

    [Fact]
    public void Load_FileWithUtf8ByteOrderMark_ReturnsEveryPreset_AndSaveWritesNoBackup()
    {
        using var dir = new PresetDir();
        File.WriteAllBytes(dir.Presets, [.. Utf8ByteOrderMark, .. System.Text.Encoding.UTF8.GetBytes(WholeFile)]);
        var store = new ExportPresetStore(dir.Presets);

        var loaded = store.Load();

        Assert.Equal(["a", "b"], loaded.Select(p => p.Name));
        store.Save(loaded);
        Assert.False(File.Exists(dir.Backup));
    }

    [Fact]
    public void Load_ByteOrderMarkFollowedByNonJson_ReturnsNoPresets_AndSaveKeepsBackup()
    {
        using var dir = new PresetDir();
        byte[] original = [.. Utf8ByteOrderMark, .. "not json"u8.ToArray()];
        File.WriteAllBytes(dir.Presets, original);
        var store = new ExportPresetStore(dir.Presets);

        var loaded = store.Load();

        Assert.Empty(loaded);
        store.Save([PresetC]);
        Assert.Equal(original, File.ReadAllBytes(dir.Backup));
    }
}
