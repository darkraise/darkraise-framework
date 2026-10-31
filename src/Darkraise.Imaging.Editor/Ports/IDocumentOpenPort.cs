using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;

namespace Darkraise.Imaging.Editor.Ports;

public sealed record OpenedDocument(IDocumentSurface Surface, ImmutableArray<ImportWarning> Warnings);

/// <summary>
/// The engine's open funnel, narrowed to app-constructible types. OpenResult carries a required
/// Document (Formats/FormatTypes.cs:38-42), so it cannot cross this seam.
/// </summary>
public interface IDocumentOpenPort
{
    /// <summary>
    /// Wraps DocumentManager.OpenAsync (Formats/DocumentManager.Open.cs:26) and throws exactly what it
    /// throws: NeedsDevelopException for camera raw (Open.cs:37-39), any other FileFormatException for
    /// a rejected file, OperationCanceledException on cancellation.
    /// </summary>
    /// <param name="slices">
    /// When non-null, the document's slices from the start, replacing any the file stored; it records no history
    /// entry and leaves the document clean. Null keeps what the file holds.
    /// </param>
    Task<OpenedDocument> OpenAsync(
        string path,
        IProgress<OperationProgress>? progress,
        CancellationToken ct,
        ImmutableArray<Slice>? slices = null
    );

    /// <summary>
    /// Wraps DocumentManager.OpenRawAsync: opens a camera raw file as a document already in develop
    /// state. Reached only from the host's NeedsDevelopException handler, because
    /// the probe — not the caller — is what decides a file is raw.
    /// </summary>
    Task<OpenedDocument> OpenRawAsync(string path, IProgress<OperationProgress>? progress, CancellationToken ct);
}
