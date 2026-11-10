using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Clipboard;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// The clipboard seam. The Win32 clipboard open/set calls stay app-side; the engine owns the pixel formats.
/// </summary>
public interface IClipboardPort
{
    Task<ClipboardDecodeResult> DecodeAsync(ClipboardPixels raw, CancellationToken ct);

    /// <summary>
    /// ClipboardCodec.EncodeAsync takes a DocumentRevision, which app tests cannot construct; the adapter
    /// resolves the document and reads CurrentRevision so the port names only a DocumentId.
    /// </summary>
    Task<ClipboardPayload> EncodeAsync(DocumentId documentId, ClipboardScope scope, LayerId? activeLayer, CancellationToken ct);

    /// <summary>What Develop shows for the document, encoded as Copy Merged would encode it after Edit in Editor (D134). The
    /// default refuses, so a port with no engine behind it keeps compiling.</summary>
    Task<ClipboardPayload> EncodeDevelopedAsync(
        DocumentId documentId,
        DevelopParameters parameters,
        DevelopCrop? crop,
        CancellationToken ct
    ) => throw new NotSupportedException("This document cannot be copied from Develop.");
}
