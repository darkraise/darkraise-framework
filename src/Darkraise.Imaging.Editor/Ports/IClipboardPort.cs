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
    Task<ClipboardPayload> EncodeAsync(
        DocumentId documentId,
        ClipboardScope scope,
        LayerId? activeLayer,
        CancellationToken ct
    );
}
