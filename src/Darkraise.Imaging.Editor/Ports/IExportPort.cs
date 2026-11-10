using System.Collections.Immutable;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Formats.Export;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Export over the document the adapter is bound to. The engine's ExportService takes a
/// DocumentRevision, which app tests cannot construct, so the adapter supplies it and the dialog
/// view-model never names one.
/// </summary>
public interface IExportPort
{
    /// <summary>The export dialog's format rows, each enabled or disabled by what the engine can encode.</summary>
    ImmutableArray<ExportFormatOption> Formats { get; }

    // Task<ExportResult>, not Task: the result carries the warnings for what the export could not
    // honour (metadata a destination container cannot hold). Declaring it as Task still COMPILES,
    // because Task<T> is a Task — which is exactly how the warnings were silently dropped.
    Task<ExportResult> ExportAsync(
        string path,
        ExportSettings settings,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    );

    Task<long> EstimateSizeAsync(ExportSettings settings, CancellationToken ct);

    /// <summary>
    /// The document's flattened picture as 8-bit straight RGBA in sRGB (modder-adoption spec §3.2): the
    /// same composite, colour conversion and depth reduction an export runs, over the current revision,
    /// off the calling thread. A host that keeps its own file format encodes from this.
    /// </summary>
    Task<FlattenedImage> FlattenToRgba8Async(CancellationToken ct = default);

    /// <summary>
    /// Exports what Develop shows for <paramref name="parameters"/> and <paramref name="crop"/>, without applying it (D134):
    /// the revision Edit in Editor would publish, baked apart and released once written. The default refuses, so a port with
    /// no engine document behind it keeps compiling.
    /// </summary>
    Task<ExportResult> ExportDevelopedAsync(
        DevelopParameters parameters,
        DevelopCrop? crop,
        string path,
        ExportSettings settings,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    ) => throw new NotSupportedException("This document cannot be exported from Develop.");
}
