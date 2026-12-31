using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Transforms;

namespace Darkraise.Imaging.Editor.Dialogs;

public enum ExportResizeMode : byte
{
    None,
    LongEdge,
    Width,
    Height,
    Percent,
}

/// <summary>
/// Hosts FR-FILE-10 and the FR-FILE-17 size estimate; the pipeline and its acceptance are doc 10 / Stage 5.
/// </summary>
public sealed class ExportAsViewModel : ObservableObject, IDisposable
{
    public static readonly TimeSpan EstimateDebounce = TimeSpan.FromMilliseconds(300);

    // An estimate is a full composite plus a full encode of the whole canvas
    // (Formats/Export/ExportService.cs:61-67), so above this it waits for an explicit request.
    public const long AutoEstimatePixelCeiling = 24_000_000;

    // AVIF, HEIC and JPEG XL take some seconds for this many, several times what the other formats take.
    public const long SlowEstimatePixelCeiling = 4_000_000;

    private readonly IExportPort _export;
    private readonly long _canvasPixels;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly ExportPresetStore? _presetStore;
    private readonly CancellationTokenSource _lifetime = new();

    private string _format = "png";
    private IExportOptionsPane _optionsPane = new PngOptionsViewModel();
    private ExportResizeMode _resizeMode = ExportResizeMode.None;
    private double _resizeValue = 2048;
    private ResampleFilter _resizeFilter = ResampleFilter.Lanczos3;
    private MetadataPolicy _metadata;
    private ExportColorMode _colorMode;
    private long? _estimatedBytes;
    private bool _estimateNeedsConfirmation;
    private string _message = "";
    private ImmutableArray<ExportPreset> _presets;
    private ExportPreset? _selectedPreset;
    private int _epoch;
    private bool _disposed;

    public ExportAsViewModel(
        IExportPort export,
        long canvasPixels,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        ExportColorMode initialColorMode = ExportColorMode.ConvertToSRgb,
        MetadataPolicy initialMetadata = MetadataPolicy.Preserve,
        ExportPresetStore? presetStore = null,
        string? fixedEstimateText = null
    )
    {
        FixedEstimateText = fixedEstimateText;
        _export = export;
        _canvasPixels = canvasPixels;
        _delay = delay ?? ((duration, ct) => Task.Delay(duration, ct));
        // ShellWindowBuilder.ShowExportDialogAsync constructs this view-model from
        // shell.Preferences.Current.ExportDefaults on every File > Export As... invocation
        // (Shell/ShellWindowBuilder.cs around line 255). Seeding happens once at construction rather
        // than on every preference change, so an edit made on another page cannot rewrite an open
        // dialog's choice.
        _colorMode = initialColorMode;
        _metadata = initialMetadata;
        _presetStore = presetStore;
        // No store means no persistence, not a crash: a caller that does not care about presets (most
        // existing tests) never touches export-presets.json, and ExportPresetStore.Load already
        // degrades a missing/corrupt file to empty on its own, so no extra try/catch belongs here.
        _presets = _presetStore?.Load() ?? ImmutableArray<ExportPreset>.Empty;
    }

    /// <summary>The text shown in place of a size estimate, or null when the dialog estimates.</summary>
    public string? FixedEstimateText { get; }

    public ImmutableArray<ExportFormatOption> Formats => _export.Formats;

    public string Format
    {
        get => _format;
        set
        {
            if (!Set(ref _format, value))
                return;
            OptionsPane = CreatePane(value);
            EstimatedBytes = null;
            Message = SelectedOption.UnsupportedNote ?? "";
            Raise(nameof(IsSelectedFormatSupported));
            _ = RequestEstimate();
        }
    }

    public ExportFormatOption SelectedOption => Formats.Single(f => f.FormatId == Format);

    public bool IsSelectedFormatSupported => SelectedOption.IsSupported;

    public IExportOptionsPane OptionsPane
    {
        get => _optionsPane;
        set => Set(ref _optionsPane, value);
    }

    public ExportResizeMode ResizeMode
    {
        get => _resizeMode;
        set => Set(ref _resizeMode, value);
    }

    public double ResizeValue
    {
        get => _resizeValue;
        set => Set(ref _resizeValue, value);
    }

    public ResampleFilter ResizeFilter
    {
        get => _resizeFilter;
        set => Set(ref _resizeFilter, value);
    }

    public MetadataPolicy Metadata
    {
        get => _metadata;
        set => Set(ref _metadata, value);
    }

    public ExportColorMode ColorMode
    {
        get => _colorMode;
        set => Set(ref _colorMode, value);
    }

    public long? EstimatedBytes
    {
        get => _estimatedBytes;
        private set => Set(ref _estimatedBytes, value);
    }

    public bool EstimateNeedsConfirmation
    {
        get => _estimateNeedsConfirmation;
        private set => Set(ref _estimateNeedsConfirmation, value);
    }

    public string Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    public ImmutableArray<ExportPreset> Presets
    {
        get => _presets;
        private set => Set(ref _presets, value);
    }

    public ExportPreset? SelectedPreset
    {
        get => _selectedPreset;
        set => Set(ref _selectedPreset, value);
    }

    public ExportSettings BuildSettings() => new(Format, OptionsPane.ToFormatOptions(), BuildResize(), Metadata, ColorMode);

    /// <summary>
    /// Applies every setting the dialog exposes — format, its options, resize, metadata and colour —
    /// not just the format. A partial apply that silently dropped the resize or metadata choice would
    /// leave BuildSettings() out of sync with the preset a person just picked.
    /// </summary>
    public void ApplyPreset(ExportPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var settings = preset.Settings;
        // Bypass the Format setter: it rebuilds OptionsPane from CreatePane(format)'s defaults, which
        // would immediately overwrite the preset's own option values below.
        _format = settings.Format;
        OptionsPane = CreatePane(_format, settings.Options);
        ApplyResize(settings.Resize);
        Metadata = settings.Metadata;
        ColorMode = settings.ColorMode;
        SelectedPreset = preset;
        // Raised unconditionally: OptionsPane's own change already resyncs the pane, but the format
        // combo and its dependents need this even when the preset's format equals the current one.
        Raise(nameof(Format));
        Raise(nameof(SelectedOption));
        Raise(nameof(IsSelectedFormatSupported));
        EstimatedBytes = null;
        Message = SelectedOption.UnsupportedNote ?? "";
        _ = RequestEstimate();
    }

    /// <summary>
    /// Saves the current settings as a preset named <paramref name="name"/>, replacing any existing
    /// preset with the same name rather than adding a duplicate. Persists through the store when one was
    /// supplied; a view-model built without one keeps presets in-memory for the session only.
    /// </summary>
    public Task SavePresetAsync(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var preset = new ExportPreset(name, BuildSettings());
        Presets = Presets.RemoveAll(p => p.Name == name).Add(preset);
        _presetStore?.Save(Presets);
        SelectedPreset = preset;
        return Task.CompletedTask;
    }

    public Task DeletePresetAsync(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Presets = Presets.RemoveAll(p => p.Name == name);
        _presetStore?.Save(Presets);
        if (SelectedPreset?.Name == name)
            SelectedPreset = null;
        return Task.CompletedTask;
    }

    public Task RequestEstimate()
    {
        int epoch = Interlocked.Increment(ref _epoch);
        if (FixedEstimateText is not null || !IsSelectedFormatSupported)
            return SkipEstimate();
        Message = ""; // what it said was about the settings before
        if (_canvasPixels > (Format is "avif" or "heic" or "jxl" ? SlowEstimatePixelCeiling : AutoEstimatePixelCeiling))
        {
            EstimatedBytes = null;
            EstimateNeedsConfirmation = true;
            return Task.CompletedTask;
        }
        return RunEstimateAsync(epoch, debounce: true);
    }

    public Task ForceEstimateAsync()
    {
        int epoch = Interlocked.Increment(ref _epoch);
        if (FixedEstimateText is not null || !IsSelectedFormatSupported)
            return SkipEstimate();
        Message = ""; // what it said was about the settings before
        return RunEstimateAsync(epoch, debounce: false);
    }

    public async Task<bool> ExportAsync(string path, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        try
        {
            var result = await _export.ExportAsync(path, BuildSettings(), progress, ct).ConfigureAwait(true);
            // The file was written, but something the settings asked for could not be honoured —
            // today, metadata a destination container cannot hold. Reporting success alone would tell
            // a user their EXIF and GPS were preserved in a file that carries none.
            Message = result.Warnings.Length == 0 ? "" : result.Warnings[0].Message;
            return true;
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            Message = Explain(ex);
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    internal static ResizeAxis ToEngineAxis(ExportResizeMode mode) =>
        mode switch
        {
            ExportResizeMode.LongEdge => ResizeAxis.LongEdge,
            ExportResizeMode.Width => ResizeAxis.Width,
            ExportResizeMode.Height => ResizeAxis.Height,
            ExportResizeMode.Percent => ResizeAxis.Percent,
            // Never cast: the engine enum has no None, so a numeric cast shifts every axis by one.
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };

    internal static IExportOptionsPane CreatePane(string format) =>
        format switch
        {
            "jpeg" => new JpegOptionsViewModel(),
            "png" => new PngOptionsViewModel(),
            "tiff" => new TiffOptionsViewModel(),
            "webp" => new WebPOptionsViewModel(),
            "gif" => new GifOptionsViewModel(),
            "avif" => new AvifOptionsViewModel(),
            "heic" => new HeicOptionsViewModel(),
            "jxl" => new JpegXlOptionsViewModel(),
            "jpeg2000" => new Jpeg2000OptionsViewModel(),
            "bmp" => new BmpOptionsViewModel(),
            "tga" => new TgaOptionsViewModel(),
            "ico" => new IcoOptionsViewModel(),
            "pnm" => new PnmOptionsViewModel(),
            "qoi" => new QoiOptionsViewModel(),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
        };

    // A preset's FormatOptions is always the record BuildSettings() produced for the same format, so a
    // mismatch here (e.g. a Png format paired with JpegOptions) means the preset is corrupt, not a case
    // to degrade silently — the exact shape ExportPresetStore.Load's own doc comment already rules out
    // for the file as a whole applies just as much to one record inside it.
    internal static IExportOptionsPane CreatePane(string format, FormatOptions options) =>
        (format, options) switch
        {
            ("jpeg", JpegOptions o) => new JpegOptionsViewModel { Quality = o.Quality, Subsampling = o.Subsampling },
            ("png", PngOptions o) => new PngOptionsViewModel { Depth = o.Depth, Alpha = o.Alpha },
            ("tiff", TiffOptions o) => new TiffOptionsViewModel { Compression = o.Compression, Depth = o.Depth },
            ("webp", WebPOptions o) => new WebPOptionsViewModel { Lossless = o.Lossless, Quality = o.Quality },
            ("gif", GifOptions o) => new GifOptionsViewModel { Dither = o.Dither },
            ("avif", AvifOptions o) => new AvifOptionsViewModel
            {
                Lossless = o.Lossless,
                Quality = o.Quality,
                Depth = o.Depth,
            },
            ("heic", HeicOptions o) => new HeicOptionsViewModel { Quality = o.Quality, Depth = o.Depth },
            ("jxl", JpegXlOptions o) => new JpegXlOptionsViewModel
            {
                Lossless = o.Lossless,
                Distance = o.Distance,
                Depth = o.Depth,
            },
            ("jpeg2000", Jpeg2000Options o) => new Jpeg2000OptionsViewModel
            {
                Lossless = o.Lossless,
                Ratio = o.Ratio,
                Depth = o.Depth,
            },
            ("bmp", BmpOptions o) => new BmpOptionsViewModel { Alpha = o.Alpha },
            ("tga", TgaOptions o) => new TgaOptionsViewModel { Alpha = o.Alpha, Rle = o.Rle },
            ("ico", IcoOptions o) => new IcoOptionsViewModel { Sizes = o.Sizes },
            ("pnm", PnmOptions o) => new PnmOptionsViewModel { Depth = o.Depth, Alpha = o.Alpha },
            ("qoi", QoiOptions o) => new QoiOptionsViewModel { Alpha = o.Alpha },
            _ => throw new ArgumentException(
                $"Format {format} does not match options type {options.GetType().Name}.",
                nameof(options)
            ),
        };

    internal static ExportResizeMode ToAppResizeMode(ResizeAxis axis) =>
        axis switch
        {
            ResizeAxis.LongEdge => ExportResizeMode.LongEdge,
            ResizeAxis.Width => ExportResizeMode.Width,
            ResizeAxis.Height => ExportResizeMode.Height,
            ResizeAxis.Percent => ExportResizeMode.Percent,
            _ => throw new ArgumentOutOfRangeException(nameof(axis), axis, null),
        };

    // What an encoder says when it does not take the picture or the settings: its size, its profile, an icon without a
    // size. Anything else, such as a full disk, is the caller's to report.
    private static bool IsRefusal(Exception ex) => ex is CodecUnavailableException or ArgumentException or FileFormatException;

    // An ArgumentException's message ends in the name of a parameter, which says nothing to a reader of the dialog.
    private static string Explain(Exception ex)
    {
        int parameter = ex is ArgumentException ? ex.Message.IndexOf(" (Parameter '", StringComparison.Ordinal) : -1;
        return parameter < 0 ? ex.Message : ex.Message[..parameter];
    }

    // Retracting the confirmation prompt is not cosmetic: ExportService.Encode composites and resizes the
    // whole canvas before it reaches the WebPOptions rejection arm, so a live "Estimate now" on an
    // unsupported format buys a full-canvas composite that is thrown away.
    private Task SkipEstimate()
    {
        EstimatedBytes = null;
        EstimateNeedsConfirmation = false;
        return Task.CompletedTask;
    }

    private ResizeOnExport? BuildResize() =>
        ResizeMode is ExportResizeMode.None ? null : new ResizeOnExport(ToEngineAxis(ResizeMode), ResizeValue, ResizeFilter);

    private void ApplyResize(ResizeOnExport? resize)
    {
        if (resize is null)
        {
            ResizeMode = ExportResizeMode.None;
            return;
        }
        ResizeMode = ToAppResizeMode(resize.Axis);
        ResizeValue = resize.Value;
        ResizeFilter = resize.Filter;
    }

    private async Task RunEstimateAsync(int epoch, bool debounce)
    {
        EstimateNeedsConfirmation = false;
        var settings = BuildSettings();
        // Read once, before the first await: Dispose cancels the source and then disposes it, and the
        // Token getter throws ObjectDisposedException from that point on.
        var ct = _lifetime.Token;
        try
        {
            if (debounce)
            {
                await _delay(EstimateDebounce, ct).ConfigureAwait(true);
                if (epoch != Volatile.Read(ref _epoch))
                    return;
            }
            // The engine token is the dialog's lifetime, never a per-request source: EstimateSizeAsync
            // memoises per (revision, settings) and captures the first caller's token into the cached Task
            // (Formats/Export/ExportService.cs:76-84, :93), so cancelling on supersede hands the next
            // caller of identical settings an already-cancelled task. Stale answers are dropped by epoch.
            long bytes = await _export.EstimateSizeAsync(settings, ct).ConfigureAwait(true);
            if (epoch != Volatile.Read(ref _epoch))
                return;
            EstimatedBytes = bytes;
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            if (epoch != Volatile.Read(ref _epoch))
                return;
            Message = Explain(ex);
            EstimatedBytes = null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
}
