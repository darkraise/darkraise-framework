using Darkraise.Imaging.Color;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Transforms;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

// FR-FILE-10's export presets. ExportPresetStoreTests (Darkraise.Imaging.Tests) already covers the store's
// own JSON round-trip and its degrade-to-empty behaviour on a missing/corrupt file — these tests are
// about the app layer built on top of it: does ApplyPreset actually move every dialog setting, does the
// view-model add no throw of its own over the store's already-safe Load(), and so on. Every test that
// touches a store points it at a temp path, never the real profile directory.
public sealed class ExportPresetTests
{
    private static string TempStorePath() =>
        Path.Combine(Path.GetTempPath(), $"df-export-preset-tests-{Guid.NewGuid():N}", "export-presets.json");

    private static ExportAsViewModel Create(ExportPresetStore? presetStore = null) =>
        new(new FakeExportPort(), canvasPixels: 1_000_000, delay: (_, _) => Task.CompletedTask, presetStore: presetStore);

    private static ExportPreset SamplePreset(string name = "Web JPEG") =>
        new(
            name,
            new ExportSettings(
                FileFormat.Jpeg,
                new JpegOptions(77, ChromaSubsampling.Y444),
                new ResizeOnExport(ResizeAxis.LongEdge, 1500, ResampleFilter.Bicubic),
                MetadataPolicy.StripAll,
                ExportColorMode.KeepWorkingProfile
            )
        );

    [Fact]
    public void ApplyPreset_SetsEveryExposedSetting_NotJustFormat()
    {
        using var vm = Create();
        var preset = SamplePreset();

        vm.ApplyPreset(preset);

        Assert.Equal(FileFormat.Jpeg, vm.Format);
        var pane = Assert.IsType<JpegOptionsViewModel>(vm.OptionsPane);
        Assert.Equal(77, pane.Quality);
        Assert.Equal(ChromaSubsampling.Y444, pane.Subsampling);
        Assert.Equal(ExportResizeMode.LongEdge, vm.ResizeMode);
        Assert.Equal(1500, vm.ResizeValue);
        Assert.Equal(ResampleFilter.Bicubic, vm.ResizeFilter);
        Assert.Equal(MetadataPolicy.StripAll, vm.Metadata);
        Assert.Equal(ExportColorMode.KeepWorkingProfile, vm.ColorMode);
        Assert.Equal(preset, vm.SelectedPreset);

        // A Format-only apply would still pass every assertion above it; round-tripping the whole
        // record through BuildSettings() is what actually catches a dropped resize or metadata choice.
        Assert.Equal(preset.Settings, vm.BuildSettings());
    }

    [Fact]
    public void ApplyPreset_WithNoResize_ClearsAnyExistingResize()
    {
        using var vm = Create();
        vm.ResizeMode = ExportResizeMode.Percent;
        vm.ResizeValue = 50;

        vm.ApplyPreset(
            new ExportPreset(
                "No resize",
                new ExportSettings(
                    FileFormat.Png,
                    new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                    Resize: null,
                    MetadataPolicy.Preserve,
                    ExportColorMode.ConvertToSRgb
                )
            )
        );

        Assert.Equal(ExportResizeMode.None, vm.ResizeMode);
        Assert.Null(vm.BuildSettings().Resize);
    }

    // The Format setter no-ops when the new value equals the current one, which would leave a naive
    // ApplyPreset skipping the options pane refresh entirely when the preset's format matches what is
    // already selected. Pins that a same-format preset still overwrites the pane's own values.
    [Fact]
    public void ApplyPreset_WhenFormatIsUnchanged_StillRefreshesTheOptionsPaneValues()
    {
        using var vm = Create(); // default format is Png, Alpha defaults to true
        var pane = Assert.IsType<PngOptionsViewModel>(vm.OptionsPane);
        Assert.True(pane.Alpha);

        vm.ApplyPreset(
            new ExportPreset(
                "Flat PNG",
                new ExportSettings(
                    FileFormat.Png,
                    new PngOptions(PixelDepthOption.Bpc16, Alpha: false),
                    Resize: null,
                    MetadataPolicy.Preserve,
                    ExportColorMode.ConvertToSRgb
                )
            )
        );

        var updatedPane = Assert.IsType<PngOptionsViewModel>(vm.OptionsPane);
        Assert.Equal(PixelDepthOption.Bpc16, updatedPane.Depth);
        Assert.False(updatedPane.Alpha);
    }

    [Fact]
    public async Task SavePresetAsync_RoundTripsThroughAStoreOnATempPath()
    {
        string path = TempStorePath();
        string dir = Path.GetDirectoryName(path)!;
        try
        {
            using var vm = Create(new ExportPresetStore(path));
            vm.Format = FileFormat.Tiff;
            vm.Metadata = MetadataPolicy.StripAll;

            await vm.SavePresetAsync("Archive TIFF");

            var reloaded = new ExportPresetStore(path).Load();
            var saved = Assert.Single(reloaded);
            Assert.Equal("Archive TIFF", saved.Name);
            Assert.Equal(vm.BuildSettings(), saved.Settings);
            Assert.Contains(vm.Presets, p => p.Name == "Archive TIFF");
            Assert.Equal("Archive TIFF", vm.SelectedPreset?.Name);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task SavePresetAsync_UnderAnExistingName_ReplacesRatherThanDuplicates()
    {
        string path = TempStorePath();
        string dir = Path.GetDirectoryName(path)!;
        try
        {
            using var vm = Create(new ExportPresetStore(path));
            vm.Format = FileFormat.Jpeg;
            await vm.SavePresetAsync("Web");

            vm.Format = FileFormat.Png; // change the settings before re-saving under the same name
            await vm.SavePresetAsync("Web");

            var stored = Assert.Single(vm.Presets);
            Assert.Equal("Web", stored.Name);
            Assert.Equal(FileFormat.Png, stored.Settings.Format);

            var reloaded = new ExportPresetStore(path).Load();
            var reloadedStored = Assert.Single(reloaded);
            Assert.Equal(FileFormat.Png, reloadedStored.Settings.Format);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task DeletePresetAsync_RemovesIt()
    {
        string path = TempStorePath();
        string dir = Path.GetDirectoryName(path)!;
        try
        {
            using var vm = Create(new ExportPresetStore(path));
            await vm.SavePresetAsync("Temp preset");
            Assert.Single(vm.Presets);

            await vm.DeletePresetAsync("Temp preset");

            Assert.Empty(vm.Presets);
            Assert.Null(vm.SelectedPreset);
            Assert.Empty(new ExportPresetStore(path).Load());
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Constructor_MissingStoreFile_YieldsAnEmptyList_WithoutThrowing()
    {
        string path = TempStorePath(); // deliberately never created

        ExportAsViewModel? vm = null;
        var ex = Record.Exception(() => vm = Create(new ExportPresetStore(path)));

        Assert.Null(ex);
        Assert.Empty(vm!.Presets);
        vm.Dispose();
    }

    [Fact]
    public void Constructor_CorruptStoreFile_YieldsAnEmptyList_WithoutThrowing()
    {
        string path = TempStorePath();
        string dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        // Not valid JSON: ExportPresetStore.Load already degrades this to empty on its own — this test
        // is asserting the view-model adds no extra throw on top, not re-proving the store's own catch.
        File.WriteAllBytes(path, [0x00, 0x01, 0xFF, 0x7B, 0x22, 0xDE, 0xAD]);
        try
        {
            ExportAsViewModel? vm = null;
            var ex = Record.Exception(() => vm = Create(new ExportPresetStore(path)));

            Assert.Null(ex);
            Assert.Empty(vm!.Presets);
            vm.Dispose();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task SavePresetAsync_WithNoStoreConfigured_UpdatesInMemoryWithoutThrowing()
    {
        using var vm = Create(); // no presetStore supplied

        await vm.SavePresetAsync("Session only");

        Assert.Single(vm.Presets);
        Assert.Equal("Session only", vm.SelectedPreset?.Name);
    }

    [Fact]
    public async Task SavePresetAsync_RejectsAWhitespaceName()
    {
        using var vm = Create();

        await Assert.ThrowsAsync<ArgumentException>(() => vm.SavePresetAsync("   "));
    }

    [Fact]
    public void ApplyPreset_WithGifOptions_RestoresTheDitherPane()
    {
        using var vm = Create();
        var preset = new ExportPreset(
            "Looping",
            new ExportSettings(
                FileFormat.Gif,
                new GifOptions(true),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.ConvertToSRgb
            )
        );

        vm.ApplyPreset(preset);

        Assert.Equal(FileFormat.Gif, vm.Format);
        Assert.True(Assert.IsType<GifOptionsViewModel>(vm.OptionsPane).Dither);
        Assert.Equal(preset.Settings, vm.BuildSettings());
    }

    [Fact]
    public async Task SavePresetAsync_Gif_RoundTripsThroughTheStore()
    {
        string path = TempStorePath();
        string dir = Path.GetDirectoryName(path)!;
        try
        {
            using var vm = Create(new ExportPresetStore(path));
            vm.Format = FileFormat.Gif;
            Assert.IsType<GifOptionsViewModel>(vm.OptionsPane).Dither = true;

            await vm.SavePresetAsync("Dithered GIF");

            var saved = Assert.Single(new ExportPresetStore(path).Load());
            Assert.Equal(new GifOptions(true), saved.Settings.Options);
            Assert.Equal(vm.BuildSettings(), saved.Settings);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    // A preset stored while WebP was a placeholder row still loads and applies.
    [Fact]
    public void ApplyPreset_WithWebPOptions_StillWorks()
    {
        using var vm = Create();
        var preset = new ExportPreset(
            "Web",
            new ExportSettings(
                FileFormat.WebP,
                new WebPOptions(true, 55),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.ConvertToSRgb
            )
        );

        vm.ApplyPreset(preset);

        var pane = Assert.IsType<WebPOptionsViewModel>(vm.OptionsPane);
        Assert.True(pane.Lossless);
        Assert.Equal(55, pane.Quality);
        Assert.Equal(preset.Settings, vm.BuildSettings());
    }
}
