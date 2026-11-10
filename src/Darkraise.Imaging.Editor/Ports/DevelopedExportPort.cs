using System.Collections.Immutable;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Formats.Export;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Export As from inside Develop (D134): the export writes the developed picture without applying it. The bake costs a
/// full-resolution develop, so it runs with the progress cell and its Cancel; a cancelled or failed bake writes nothing
/// and says so once, in its own words, and the dialog then closes quietly.
/// </summary>
internal sealed class DevelopedExportPort(
    IExportPort inner,
    DevelopParameters parameters,
    DevelopCrop? crop,
    OperationTracker? operations,
    Action<string> report
) : IExportPort
{
    internal const string OperationName = "Developing for export";

    internal static string Failed(string reason) => $"Export from Develop failed: {reason.TrimEnd('.')}.";

    public ImmutableArray<ExportFormatOption> Formats => inner.Formats;

    public async Task<ExportResult> ExportAsync(
        string path,
        ExportSettings settings,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var scope = operations?.Begin(OperationName, cts, longRunning: false);
        try
        {
            return await inner.ExportDevelopedAsync(parameters, crop, path, settings, progress, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            report(Failed(ex is OperationCanceledException ? "it was cancelled" : ex.Message));
            throw new OperationCanceledException(ex.Message, ex);
        }
    }

    public Task<long> EstimateSizeAsync(ExportSettings settings, CancellationToken ct) =>
        Task.FromException<long>(new NotSupportedException("A picture exported from Develop is sized once it is written."));

    public Task<FlattenedImage> FlattenToRgba8Async(CancellationToken ct = default) =>
        Task.FromException<FlattenedImage>(new NotSupportedException("Flatten the document outside Develop."));
}
