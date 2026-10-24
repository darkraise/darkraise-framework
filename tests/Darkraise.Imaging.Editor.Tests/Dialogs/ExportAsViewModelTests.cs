using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Transforms;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

public sealed class ExportAsViewModelTests
{
    private static ExportAsViewModel Create(
        FakeExportPort port,
        long canvasPixels = 1_000_000,
        TaskCompletionSource? debounceGate = null
    ) => new(port, canvasPixels, (_, _) => debounceGate?.Task ?? Task.CompletedTask);

    [Fact]
    public void Constructor_DefaultsToTheEngineDefaults_WhenNoPreferenceIsSupplied()
    {
        using var vm = Create(new FakeExportPort());

        Assert.Equal(ExportColorMode.ConvertToSRgb, vm.ColorMode);
        Assert.Equal(MetadataPolicy.Preserve, vm.Metadata);
    }

    [Fact]
    public void Constructor_SeedsColorModeAndMetadata_FromTheSuppliedOpeningValues()
    {
        // Pins the seam D1's dialog host will fill from ExportDefaultsSettings: a supplied opening
        // value reaches BuildSettings(), the same call ExportAsync and EstimateSizeAsync both drive.
        // Nothing in src/ passes these arguments yet, so this proves the parameters work, not that
        // the persisted preference is live.
        using var vm = new ExportAsViewModel(
            new FakeExportPort(),
            canvasPixels: 1_000_000,
            delay: (_, _) => Task.CompletedTask,
            initialColorMode: ExportColorMode.KeepWorkingProfile,
            initialMetadata: MetadataPolicy.StripAll
        );

        Assert.Equal(ExportColorMode.KeepWorkingProfile, vm.ColorMode);
        Assert.Equal(MetadataPolicy.StripAll, vm.Metadata);
        Assert.Equal(ExportColorMode.KeepWorkingProfile, vm.BuildSettings().ColorMode);
        Assert.Equal(MetadataPolicy.StripAll, vm.BuildSettings().Metadata);
    }

    [Theory]
    [InlineData(FileFormat.Jpeg, typeof(JpegOptions))]
    [InlineData(FileFormat.Png, typeof(PngOptions))]
    [InlineData(FileFormat.Tiff, typeof(TiffOptions))]
    [InlineData(FileFormat.WebP, typeof(WebPOptions))]
    public void BuildSettings_KeepsFormatAndOptionsInLockstep(FileFormat format, Type options)
    {
        using var vm = Create(new FakeExportPort());
        vm.Format = format;

        var settings = vm.BuildSettings();

        // ExportService.Encode dispatches on Options' runtime type, never on Format
        // (Formats/Export/ExportService.cs:144-155), so asserting Format alone proves nothing.
        Assert.Equal(format, settings.Format);
        Assert.IsType(options, settings.Options);
    }

    // The theory above cannot see the Png row of the pane table: Png is the default, so setting the
    // property to it is a no-op and the switch arm never runs.
    [Theory]
    [InlineData(FileFormat.Jpeg, typeof(JpegOptionsViewModel))]
    [InlineData(FileFormat.Png, typeof(PngOptionsViewModel))]
    [InlineData(FileFormat.Tiff, typeof(TiffOptionsViewModel))]
    [InlineData(FileFormat.WebP, typeof(WebPOptionsViewModel))]
    public void CreatePane_MapsEveryOfferedFormatToItsOwnPane(FileFormat format, Type pane)
    {
        Assert.IsType(pane, ExportAsViewModel.CreatePane(format));
    }

    [Fact]
    public void CreatePane_RejectsAFormatTheDialogDoesNotOffer()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ExportAsViewModel.CreatePane(FileFormat.Dfp));
    }

    [Theory]
    [InlineData(ExportResizeMode.LongEdge, ResizeAxis.LongEdge)]
    [InlineData(ExportResizeMode.Width, ResizeAxis.Width)]
    [InlineData(ExportResizeMode.Height, ResizeAxis.Height)]
    [InlineData(ExportResizeMode.Percent, ResizeAxis.Percent)]
    public void ResizeMode_MapsExplicitlyToTheEngineAxis(ExportResizeMode mode, ResizeAxis expected)
    {
        using var vm = Create(new FakeExportPort());
        vm.ResizeMode = mode;
        vm.ResizeValue = 2048;

        var resize = vm.BuildSettings().Resize;

        // A raw numeric cast over an app enum carrying a None member shifts every row by one.
        Assert.Equal(expected, resize!.Axis);
        Assert.Equal(2048, resize.Value);
        Assert.Equal(ResampleFilter.Lanczos3, resize.Filter); // there is no ResampleFilter.Lanczos
    }

    [Fact]
    public void ToEngineAxis_RejectsNone_BecauseTheEngineEnumHasNoSuchMember()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ExportAsViewModel.ToEngineAxis(ExportResizeMode.None));
    }

    [Fact]
    public void ResizeMode_None_YieldsNoResize()
    {
        using var vm = Create(new FakeExportPort());
        vm.ResizeMode = ExportResizeMode.None;

        Assert.Null(vm.BuildSettings().Resize);
    }

    // The theory above sets ResizeValue to its own default and never touches ResizeFilter, so neither
    // reaching the engine record from the view-model is visible there.
    [Fact]
    public void Resize_CarriesTheViewModelsValueAndFilter()
    {
        using var vm = Create(new FakeExportPort());
        vm.ResizeMode = ExportResizeMode.Percent;
        vm.ResizeValue = 37.5;
        vm.ResizeFilter = ResampleFilter.Bicubic;

        var resize = vm.BuildSettings().Resize!;

        Assert.Equal(ResizeAxis.Percent, resize.Axis);
        Assert.Equal(37.5, resize.Value);
        Assert.Equal(ResampleFilter.Bicubic, resize.Filter);
    }

    [Fact]
    public void Defaults_AreTheShippedOnes()
    {
        using var vm = Create(new FakeExportPort());

        Assert.Equal(FileFormat.Png, vm.Format);
        Assert.IsType<PngOptionsViewModel>(vm.OptionsPane);
        Assert.True(vm.IsSelectedFormatSupported);
        Assert.Equal(ExportResizeMode.None, vm.ResizeMode);
        Assert.Null(vm.EstimatedBytes);
        Assert.False(vm.EstimateNeedsConfirmation);
        Assert.Equal("", vm.Message);
        Assert.Equal(ExportFormats.All.ToArray(), vm.Formats.ToArray());

        var settings = vm.BuildSettings();

        Assert.Equal(FileFormat.Png, settings.Format);
        Assert.Null(settings.Resize);
        Assert.Equal(MetadataPolicy.Preserve, settings.Metadata);
        Assert.Equal(ExportColorMode.ConvertToSRgb, settings.ColorMode);
    }

    [Fact]
    public void MetadataAndColorMode_FlowIntoSettings()
    {
        using var vm = Create(new FakeExportPort());
        vm.Metadata = MetadataPolicy.StripAll;
        vm.ColorMode = ExportColorMode.KeepWorkingProfile;

        var settings = vm.BuildSettings();

        Assert.Equal(MetadataPolicy.StripAll, settings.Metadata);
        Assert.Equal(ExportColorMode.KeepWorkingProfile, settings.ColorMode);
    }

    [Fact]
    public void JpegPane_FlowsQualityAndSubsamplingIntoSettings()
    {
        using var vm = Create(new FakeExportPort());
        vm.Format = FileFormat.Jpeg;
        var pane = Assert.IsType<JpegOptionsViewModel>(vm.OptionsPane);
        pane.Quality = 82;
        pane.Subsampling = ChromaSubsampling.Y444;

        var options = Assert.IsType<JpegOptions>(vm.BuildSettings().Options);

        Assert.Equal(82, options.Quality);
        Assert.Equal(ChromaSubsampling.Y444, options.Subsampling);
    }

    [Fact]
    public void PngPane_FlowsDepthAndAlphaIntoSettings()
    {
        using var vm = Create(new FakeExportPort());
        var pane = Assert.IsType<PngOptionsViewModel>(vm.OptionsPane);
        pane.Depth = PixelDepthOption.Bpc16;
        pane.Alpha = false;

        var options = Assert.IsType<PngOptions>(vm.BuildSettings().Options);

        Assert.Equal(PixelDepthOption.Bpc16, options.Depth);
        Assert.False(options.Alpha);
    }

    [Fact]
    public void TiffPane_FlowsCompressionAndDepthIntoSettings()
    {
        using var vm = Create(new FakeExportPort());
        vm.Format = FileFormat.Tiff;
        var pane = Assert.IsType<TiffOptionsViewModel>(vm.OptionsPane);
        pane.Compression = TiffCompression.Zip;
        pane.Depth = PixelDepthOption.Bpc16;

        var options = Assert.IsType<TiffOptions>(vm.BuildSettings().Options);

        Assert.Equal(TiffCompression.Zip, options.Compression);
        Assert.Equal(PixelDepthOption.Bpc16, options.Depth);
    }

    [Fact]
    public void WebPPane_FlowsLosslessAndQualityIntoSettings()
    {
        using var vm = Create(new FakeExportPort());
        vm.Format = FileFormat.WebP;
        var pane = Assert.IsType<WebPOptionsViewModel>(vm.OptionsPane);
        pane.Lossless = true;
        pane.Quality = 55;

        var options = Assert.IsType<WebPOptions>(vm.BuildSettings().Options);

        Assert.True(options.Lossless);
        Assert.Equal(55, options.Quality);
    }

    [Fact]
    public void OptionPanes_CarryTheShippedDefaults()
    {
        var jpeg = Assert.IsType<JpegOptions>(new JpegOptionsViewModel().ToFormatOptions());
        Assert.Equal(90, jpeg.Quality);
        Assert.Equal(ChromaSubsampling.Y420, jpeg.Subsampling);

        var png = Assert.IsType<PngOptions>(new PngOptionsViewModel().ToFormatOptions());
        Assert.Equal(PixelDepthOption.Bpc8, png.Depth);
        Assert.True(png.Alpha);

        var tiff = Assert.IsType<TiffOptions>(new TiffOptionsViewModel().ToFormatOptions());
        Assert.Equal(TiffCompression.Lzw, tiff.Compression);
        Assert.Equal(PixelDepthOption.Bpc8, tiff.Depth);

        var webp = Assert.IsType<WebPOptions>(new WebPOptionsViewModel().ToFormatOptions());
        Assert.False(webp.Lossless);
        Assert.Equal(80, webp.Quality);
    }

    // WicEncoder maps 1-100 linearly onto 0.01-1.0 (src/Darkraise.Win32UI/Imaging/Wic/WicEncoder.cs), so 0 is out of range.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(101, 100)]
    [InlineData(82, 82)]
    public void Quality_IsClampedToTheEncoderRange(int input, int expected)
    {
        var jpeg = Assert.IsType<JpegOptions>(new JpegOptionsViewModel { Quality = input }.ToFormatOptions());
        var webp = Assert.IsType<WebPOptions>(new WebPOptionsViewModel { Quality = input }.ToFormatOptions());

        Assert.Equal(expected, jpeg.Quality);
        Assert.Equal(expected, webp.Quality);
    }

    [Fact]
    public async Task Estimate_DebouncesRapidChanges_ToOneEngineCall()
    {
        var port = new FakeExportPort();
        var gate = new TaskCompletionSource();
        using var vm = Create(port, debounceGate: gate);

        vm.Format = FileFormat.Jpeg;
        vm.Format = FileFormat.Tiff;
        var last = vm.RequestEstimate();
        gate.SetResult();
        // Never a bare `await`: xUnit v3 passes a test whose body ends in an unhandled
        // OperationCanceledException, which would turn a regression here from failing into passing.
        Assert.Null(await Record.ExceptionAsync(() => last));
        Assert.Equal(TaskStatus.RanToCompletion, last.Status);

        var call = Assert.Single(port.Estimates);
        Assert.IsType<TiffOptions>(call.Settings.Options);
    }

    [Fact]
    public async Task Estimate_SupersededRequest_IsDroppedWithoutCancellingTheEngineToken()
    {
        var port = new FakeExportPort { AutoCompleteEstimates = false };
        using var vm = Create(port);

        var first = vm.RequestEstimate();
        vm.OptionsPane = new PngOptionsViewModel { Alpha = false };
        var second = vm.RequestEstimate();

        port.Estimates[1].Completion.SetResult(222);
        // Never a bare `await`: an escaping OperationCanceledException would silently pass this test
        // and take the epoch guard's only coverage with it.
        Assert.Null(await Record.ExceptionAsync(() => second));
        port.Estimates[0].Completion.SetResult(111);
        Assert.Null(await Record.ExceptionAsync(() => first));
        Assert.Equal(TaskStatus.RanToCompletion, first.Status);
        Assert.Equal(TaskStatus.RanToCompletion, second.Status);

        Assert.Equal(222, vm.EstimatedBytes); // the stale answer must not win
        // Cancelling the superseded token would poison ExportService's memoised task (ExportService.cs:93).
        Assert.False(port.Estimates[0].Token.IsCancellationRequested);
    }

    [Fact]
    public async Task Estimate_DebounceUsesTheDeclaredDelay_AndTheDialogLifetimeToken()
    {
        var port = new FakeExportPort();
        var gate = new TaskCompletionSource();
        var seen = TimeSpan.MinValue;
        CancellationToken token = default;
        using var vm = new ExportAsViewModel(
            port,
            1_000_000,
            (duration, ct) =>
            {
                seen = duration;
                token = ct;
                return gate.Task.WaitAsync(ct);
            }
        );

        var pending = vm.RequestEstimate();

        Assert.Equal(TimeSpan.FromMilliseconds(300), seen);
        Assert.False(token.IsCancellationRequested);

        vm.Dispose();

        // Closing the dialog mid-debounce must not leave a faulted fire-and-forget task behind:
        // DiagnosticsBootstrap hooks TaskScheduler.UnobservedTaskException.
        // Not a bare `await pending`: xUnit v3 reports a test whose body ends in an unhandled
        // OperationCanceledException as passed, so awaiting directly would hide exactly this defect.
        Assert.Null(await Record.ExceptionAsync(() => pending));
        Assert.Equal(TaskStatus.RanToCompletion, pending.Status);
        Assert.True(token.IsCancellationRequested);
        Assert.Empty(port.Estimates);
    }

    [Fact]
    public void Dispose_IsIdempotent()
    {
        var vm = Create(new FakeExportPort());

        vm.Dispose();
        vm.Dispose(); // a WindowDialog host can close through more than one path
    }

    [Fact]
    public async Task Estimate_IsSkippedForTheUnsupportedFormat()
    {
        var port = new FakeExportPort();
        using var vm = Create(port);
        vm.Format = FileFormat.WebP;

        await vm.RequestEstimate();

        Assert.Empty(port.Estimates);
        Assert.Null(vm.EstimatedBytes);
        Assert.False(vm.IsSelectedFormatSupported);
        Assert.Contains("Stage 7", vm.Message);
    }

    [Fact]
    public async Task ForceEstimate_IsSkippedForTheUnsupportedFormat()
    {
        var port = new FakeExportPort();
        using var vm = Create(port);
        vm.Format = FileFormat.WebP;

        await vm.ForceEstimateAsync();

        Assert.Empty(port.Estimates);
        Assert.Null(vm.EstimatedBytes);
    }

    [Fact]
    public async Task SwitchingToTheUnsupportedFormat_RetractsTheConfirmationPrompt()
    {
        var port = new FakeExportPort();
        using var vm = Create(port, canvasPixels: ExportAsViewModel.AutoEstimatePixelCeiling + 1);
        vm.Format = FileFormat.Jpeg;

        await vm.RequestEstimate();
        Assert.True(vm.EstimateNeedsConfirmation);

        vm.Format = FileFormat.WebP;

        // A live "Estimate now" here buys a full-canvas composite that ExportService.Encode throws away
        // when it reaches the WebPOptions arm.
        Assert.False(vm.EstimateNeedsConfirmation);
        await vm.ForceEstimateAsync();
        Assert.Empty(port.Estimates);
    }

    [Fact]
    public async Task Estimate_CodecUnavailable_ClearsTheStaleEstimateAndShowsTheNote()
    {
        var port = new FakeExportPort();
        using var vm = Create(port);

        await vm.RequestEstimate();
        Assert.Equal(port.EstimateResult, vm.EstimatedBytes);

        port.EstimateFailure = new CodecUnavailableException("WebP export is not implemented until Stage 7.");
        vm.Metadata = MetadataPolicy.StripAll;
        var pending = vm.RequestEstimate();

        Assert.Null(await Record.ExceptionAsync(() => pending));
        Assert.Null(vm.EstimatedBytes);
        Assert.Contains("Stage 7", vm.Message);
    }

    [Fact]
    public async Task Estimate_OnALargeCanvas_WaitsForAnExplicitRequest()
    {
        var port = new FakeExportPort();
        using var vm = Create(port, canvasPixels: ExportAsViewModel.AutoEstimatePixelCeiling + 1);

        await vm.RequestEstimate();
        Assert.Empty(port.Estimates);
        Assert.True(vm.EstimateNeedsConfirmation);

        await vm.ForceEstimateAsync();
        Assert.Single(port.Estimates);
        Assert.Equal(port.EstimateResult, vm.EstimatedBytes);
    }

    [Fact]
    public async Task Estimate_AtExactlyTheCeiling_StillRunsAutomatically()
    {
        var port = new FakeExportPort();
        using var vm = Create(port, canvasPixels: ExportAsViewModel.AutoEstimatePixelCeiling);

        await vm.RequestEstimate();

        Assert.Equal(24_000_000L, ExportAsViewModel.AutoEstimatePixelCeiling);
        Assert.Single(port.Estimates);
        Assert.False(vm.EstimateNeedsConfirmation);
    }

    [Fact]
    public async Task Export_ForwardsThePathAndTheBuiltSettings()
    {
        var port = new FakeExportPort();
        using var vm = Create(port);
        vm.Format = FileFormat.Tiff;
        vm.Metadata = MetadataPolicy.StripAll;

        Assert.True(await vm.ExportAsync(@"C:\out.tif", null, TestContext.Current.CancellationToken));

        var (path, settings) = Assert.Single(port.Exports);
        Assert.Equal(@"C:\out.tif", path);
        Assert.Equal(FileFormat.Tiff, settings.Format);
        Assert.IsType<TiffOptions>(settings.Options);
        Assert.Equal(MetadataPolicy.StripAll, settings.Metadata);
        Assert.Equal("", vm.Message);
    }

    [Fact]
    public async Task Export_CodecUnavailable_DegradesInsteadOfThrowing()
    {
        var port = new FakeExportPort
        {
            ExportFailure = new CodecUnavailableException("WebP export is not implemented until Stage 7."),
        };
        using var vm = Create(port);
        vm.Format = FileFormat.WebP;

        Assert.False(await vm.ExportAsync(@"C:\out.webp", null, TestContext.Current.CancellationToken));
        Assert.Contains("Stage 7", vm.Message);
    }

    [Fact]
    public void Formats_OfferJpegPngTiffEnabled_AndWebPDisabled()
    {
        Assert.Equal(
            [FileFormat.Jpeg, FileFormat.Png, FileFormat.Tiff],
            ExportFormats.All.Where(f => f.IsSupported).Select(f => f.Format).ToArray()
        );
        var webp = ExportFormats.All.Single(f => f.Format == FileFormat.WebP);
        Assert.False(webp.IsSupported);
        Assert.Contains("Stage 7", webp.UnsupportedNote!);
    }

    [Theory]
    [InlineData(0, FileFormat.Jpeg, "JPEG", ".jpg", true, null)]
    [InlineData(1, FileFormat.Png, "PNG", ".png", true, null)]
    [InlineData(2, FileFormat.Tiff, "TIFF", ".tif", true, null)]
    [InlineData(3, FileFormat.WebP, "WebP", ".webp", false, "WebP export is not implemented until Stage 7.")]
    public void ExportFormats_PinEveryRow(
        int index,
        FileFormat format,
        string label,
        string extension,
        bool supported,
        string? note
    )
    {
        Assert.Equal(4, ExportFormats.All.Length);

        var option = ExportFormats.All[index];

        Assert.Equal(format, option.Format);
        Assert.Equal(label, option.Label);
        Assert.Equal(extension, option.Extension);
        Assert.Equal(supported, option.IsSupported);
        Assert.Equal(note, option.UnsupportedNote);
    }

    // The export dialog's two FileFormat switches (ExportAsViewModel.CreatePane) are fed only from
    // ExportFormats.All, a fixed list of export targets; a plug-in format is never among them, so the
    // switches need no Plugin arm and refuse it like any other non-target.
    [Fact]
    public void TheExportDialog_OffersNoPluginFormat_AndBuildsNoPaneForOne()
    {
        Assert.DoesNotContain(ExportFormats.All, f => f.Format == FileFormat.Plugin);
        Assert.Throws<ArgumentOutOfRangeException>(() => ExportAsViewModel.CreatePane(FileFormat.Plugin));
        Assert.Throws<ArgumentException>(() =>
            ExportAsViewModel.CreatePane(FileFormat.Plugin, new PngOptions(PixelDepthOption.Bpc8, Alpha: true))
        );
    }

    [Fact]
    public void AFixedEstimateText_TurnsEstimatingOff()
    {
        var port = new FakeExportPort();
        using var vm = new ExportAsViewModel(port, 100, fixedEstimateText: "Size estimated after export");

        _ = vm.RequestEstimate();
        _ = vm.ForceEstimateAsync();

        Assert.Empty(port.Estimates);
        Assert.Equal("Size estimated after export", vm.FixedEstimateText);
    }
}
