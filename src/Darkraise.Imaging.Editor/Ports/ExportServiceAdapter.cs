using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Formats.Export;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Binds one open document's current revision to the engine's ExportService, so the dialog view-model never
/// names DocumentRevision (which app tests cannot construct).
/// </summary>
public sealed class ExportServiceAdapter : IExportPort, IDisposable
{
    private readonly ExportService _service;
    private readonly Document _document;

    // Guards nothing, since the adapter owns nothing to release. darkfoto's DocumentSurfacePortsTests reads it by
    // reflection to check that a closing surface disposes its export adapter, so it stays until that test changes.
    private bool _disposed;

    public ExportServiceAdapter(EngineRuntime engine, Document document)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _service = engine.Export;
        _document = document;
        Formats = ExportFormats.For(engine.Documents.Codecs, engine.WebPUnavailableNote);
    }

    public ImmutableArray<ExportFormatOption> Formats { get; }

    public Task<ExportResult> ExportAsync(
        string path,
        ExportSettings settings,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    ) => _service.ExportAsync(_document.CurrentRevision, path, settings, progress, ct);

    public async Task<ExportResult> ExportDevelopedAsync(
        DevelopParameters parameters,
        DevelopCrop? crop,
        string path,
        ExportSettings settings,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        using var detached = await _document.RenderDevelopedAsync(parameters, crop, ct).ConfigureAwait(false);
        return await _service.ExportAsync(detached.Revision, path, settings, progress, ct).ConfigureAwait(false);
    }

    public Task<long> EstimateSizeAsync(ExportSettings settings, CancellationToken ct) =>
        _service.EstimateSizeAsync(_document.CurrentRevision, settings, ct);

    // Pinned for the flatten's whole duration: a command publishing meanwhile must not free the tiles the
    // composite is still reading. PinForComposite is the document's public pin.
    public Task<FlattenedImage> FlattenToRgba8Async(CancellationToken ct = default) =>
        Task.Run(
            () =>
            {
                using var pin = _document.PinForComposite();
                return _service.FlattenToRgba8(pin.Revision, ct);
            },
            ct
        );

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
    }
}
