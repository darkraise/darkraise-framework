using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Clipboard;

namespace Darkraise.Imaging.Editor.Ports;

public sealed class ClipboardCodecAdapter(EngineRuntime engine) : IClipboardPort
{
    public Task<ClipboardDecodeResult> DecodeAsync(ClipboardPixels raw, CancellationToken ct) =>
        engine.Clipboard.DecodeAsync(raw, ct);

    public Task<ClipboardPayload> EncodeAsync(
        DocumentId documentId,
        ClipboardScope scope,
        LayerId? activeLayer,
        CancellationToken ct
    )
    {
        var document =
            engine.Documents.OpenDocuments.FirstOrDefault(d => d.Id == documentId)
            ?? throw new InvalidOperationException($"Document {documentId.Value} is not open.");
        return engine.Clipboard.EncodeAsync(document.CurrentRevision, scope, activeLayer, ct);
    }
}
