using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Formats.Wic;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Binds one open document's current revision to the engine's ExportService, so the dialog view-model never
/// names DocumentRevision (which app tests cannot construct).
/// </summary>
public sealed class ExportServiceAdapter : IExportPort, IDisposable
{
    private readonly WicFactory _factory;
    private readonly ExportService _service;
    private readonly Document _document;
    private bool _disposed;

    public ExportServiceAdapter(EngineRuntime engine, Document document)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _factory = new WicFactory();
        _service = new ExportService(new WicEncoder(_factory), engine.Color);
        _document = document;
    }

    public Task<ExportResult> ExportAsync(
        string path,
        ExportSettings settings,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    ) => _service.ExportAsync(_document.CurrentRevision, path, settings, progress, ct);

    public Task<long> EstimateSizeAsync(ExportSettings settings, CancellationToken ct) =>
        _service.EstimateSizeAsync(_document.CurrentRevision, settings, ct);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _factory.Dispose();
    }
}
