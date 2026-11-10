using Darkraise.Imaging;
using Darkraise.Imaging.Develop;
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
    ) => engine.Clipboard.EncodeAsync(Find(documentId).CurrentRevision, scope, activeLayer, ct);

    public async Task<ClipboardPayload> EncodeDevelopedAsync(
        DocumentId documentId,
        DevelopParameters parameters,
        DevelopCrop? crop,
        CancellationToken ct
    )
    {
        using var detached = await Find(documentId).RenderDevelopedAsync(parameters, crop, ct).ConfigureAwait(false);
        return await engine
            .Clipboard.EncodeAsync(detached.Revision, ClipboardScope.MergedInSelection, null, ct)
            .ConfigureAwait(false);
    }

    private Document Find(DocumentId documentId) =>
        engine.Documents.OpenDocuments.FirstOrDefault(d => d.Id == documentId)
        ?? throw new InvalidOperationException($"Document {documentId.Value} is not open.");
}
