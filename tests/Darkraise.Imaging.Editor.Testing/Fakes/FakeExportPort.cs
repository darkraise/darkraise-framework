using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

public sealed class FakeExportPort : IExportPort
{
    public sealed record EstimateCall(ExportSettings Settings, CancellationToken Token)
    {
        public TaskCompletionSource<long> Completion { get; } = new();
    }

    public List<EstimateCall> Estimates { get; } = [];
    public List<(string Path, ExportSettings Settings)> Exports { get; } = [];

    /// <summary>The rows the dialog offers: WebP with the framework's default unsupported note, every other one live.</summary>
    public static ImmutableArray<ExportFormatOption> DefaultFormats { get; } =
    [
        new("jpeg", "JPEG", ".jpg", true, null),
        new("png", "PNG", ".png", true, null),
        new("tiff", "TIFF", ".tif", true, null),
        new("gif", "GIF", ".gif", true, null),
        new("webp", "WebP", ".webp", false, "WebP export needs a codec that encodes webp (EngineOptions.Codecs)."),
        new("avif", "AVIF", ".avif", true, null),
        new("heic", "HEIC", ".heic", true, null),
        new("jxl", "JPEG XL", ".jxl", true, null),
        new("jpeg2000", "JPEG 2000", ".jp2", true, null),
        new("bmp", "BMP", ".bmp", true, null),
        new("tga", "TGA", ".tga", true, null),
        new("ico", "ICO", ".ico", true, null),
        new("pnm", "PNM", ".pnm", true, null),
        new("qoi", "QOI", ".qoi", true, null),
    ];

    public ImmutableArray<ExportFormatOption> Formats { get; set; } = DefaultFormats;
    public IProgress<OperationProgress>? LastProgress { get; private set; }
    public long EstimateResult { get; set; } = 123_456;
    public bool AutoCompleteEstimates { get; set; } = true;
    public Exception? ExportFailure { get; set; }
    public Exception? EstimateFailure { get; set; }

    /// <summary>
    /// Full control over progress reporting and cancellation observation, for tests proving the
    /// OperationTracker seam — takes priority over <see cref="ExportFailure"/>.
    /// </summary>
    public Func<
        string,
        ExportSettings,
        IProgress<OperationProgress>?,
        CancellationToken,
        Task<ExportResult>
    >? ExportBehavior { get; set; }

    public Task<long> EstimateSizeAsync(ExportSettings settings, CancellationToken ct)
    {
        var call = new EstimateCall(settings, ct);
        Estimates.Add(call);
        if (EstimateFailure is not null)
            call.Completion.SetException(EstimateFailure);
        else if (AutoCompleteEstimates)
            call.Completion.SetResult(EstimateResult);
        return call.Completion.Task;
    }

    // What the port hands back when a test does not override it: a successful export with no
    // warnings. Tests that care about warnings set ExportResult.
    public ExportResult ExportResult { get; set; } = new([]);

    public Task<ExportResult> ExportAsync(
        string path,
        ExportSettings settings,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        Exports.Add((path, settings));
        LastProgress = progress;
        if (ExportBehavior is { } behavior)
            return behavior(path, settings, progress, ct);
        return ExportFailure is null ? Task.FromResult(ExportResult) : Task.FromException<ExportResult>(ExportFailure);
    }

    /// <summary>What <see cref="FlattenToRgba8Async"/> hands back: a 4×4 transparent picture unless a test sets one.</summary>
    public FlattenedImage Flattened { get; set; } = new(new SizeI(4, 4), new byte[4 * 4 * 4]);

    public int FlattenCalls { get; private set; }

    public Exception? FlattenFailure { get; set; }

    public Task<FlattenedImage> FlattenToRgba8Async(CancellationToken ct = default)
    {
        FlattenCalls++;
        return FlattenFailure is null ? Task.FromResult(Flattened) : Task.FromException<FlattenedImage>(FlattenFailure);
    }
}
