using System.Collections.Immutable;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

public sealed class FakeClipboardTransport : IClipboardTransport
{
    private readonly Dictionary<ClipboardSourceFormat, byte[]> _bytes = [];

    public int BusyFailuresRemaining { get; set; }

    /// <summary>Busy failures charged only to the read calls, so a test can lock one call and not the probe.</summary>
    public int BusyReadFailuresRemaining { get; set; }

    public int AvailableCalls { get; private set; }
    public int ReadCalls { get; private set; }
    public int WriteCalls { get; private set; }
    public ImmutableArray<string> Paths { get; set; } = [];
    public ClipboardPayload? Written { get; private set; }

    public FakeClipboardTransport Offer(ClipboardSourceFormat format, params byte[] bytes)
    {
        _bytes[format] = bytes;
        return this;
    }

    public IReadOnlyList<ClipboardSourceFormat> AvailableFormats()
    {
        AvailableCalls++;
        ThrowIfBusy();
        var formats = _bytes.Keys.ToList();
        if (!Paths.IsDefaultOrEmpty)
            formats.Add(ClipboardSourceFormat.HdropPaths);
        return formats;
    }

    public ReadOnlyMemory<byte> ReadBytes(ClipboardSourceFormat format)
    {
        ReadCalls++;
        ThrowIfBusy();
        ThrowIfReadBusy();
        return _bytes[format];
    }

    public ImmutableArray<string> ReadPaths()
    {
        ReadCalls++;
        ThrowIfBusy();
        ThrowIfReadBusy();
        return Paths;
    }

    public void WriteTransaction(ClipboardPayload payload)
    {
        WriteCalls++;
        ThrowIfBusy();
        Written = payload;
    }

    /// <summary>The clipboard's text, or null for none; <see cref="WriteText"/> sets it.</summary>
    public string? Text { get; set; }

    public string? ReadText()
    {
        ReadCalls++;
        ThrowIfBusy();
        ThrowIfReadBusy();
        return Text;
    }

    public void WriteText(string text)
    {
        WriteCalls++;
        ThrowIfBusy();
        Text = text;
    }

    private void ThrowIfBusy()
    {
        if (BusyFailuresRemaining-- > 0)
            throw new ClipboardBusyException("clipboard is locked by another process");
    }

    private void ThrowIfReadBusy()
    {
        if (BusyReadFailuresRemaining-- > 0)
            throw new ClipboardBusyException("clipboard is locked by another process");
    }
}

public sealed class FakeClipboardPort : IClipboardPort
{
    public List<ClipboardPixels> Decoded { get; } = [];
    public List<ClipboardDecodeResult> Results { get; } = [];
    public List<(DocumentId Document, ClipboardScope Scope, LayerId? ActiveLayer)> Encoded { get; } = [];
    public TileSurface? DecodedSurface { get; set; }
    public bool DecodedHasAlpha { get; set; } = true;

    /// <summary>When set, overrides the echo below so a test can watch the image branch forward the codec's paths.</summary>
    public ImmutableArray<string> DecodedPaths { get; set; }

    /// <summary>Stands in for the codec rejecting a malformed payload, which the real codec does by throwing.</summary>
    public Exception? DecodeFailure { get; set; }

    /// <summary>
    /// Stands in for the codec refusing the named layer, which ClipboardCodec.FlattenActiveLayer does by
    /// throwing InvalidLayerOperationException — there is no CommandResult on the encode path.
    /// </summary>
    public Exception? EncodeFailure { get; set; }

    public ClipboardPayload Payload { get; set; } = new(new byte[] { 1 }, new byte[] { 2 }, new byte[] { 3 });

    public Task<ClipboardDecodeResult> DecodeAsync(ClipboardPixels raw, CancellationToken ct)
    {
        Decoded.Add(raw);
        if (DecodeFailure is not null)
            return Task.FromException<ClipboardDecodeResult>(DecodeFailure);
        ImmutableArray<string> paths = DecodedPaths.IsDefault
            ? (raw.Format == ClipboardFormat.HdropPaths ? raw.Paths : [])
            : DecodedPaths;
        var result = new ClipboardDecodeResult(DecodedSurface, paths, DecodedHasAlpha);
        Results.Add(result);
        return Task.FromResult(result);
    }

    public Task<ClipboardPayload> EncodeAsync(
        DocumentId documentId,
        ClipboardScope scope,
        LayerId? activeLayer,
        CancellationToken ct
    )
    {
        Encoded.Add((documentId, scope, activeLayer));
        if (EncodeFailure is not null)
            return Task.FromException<ClipboardPayload>(EncodeFailure);
        return Task.FromResult(Payload);
    }

    public List<(DocumentId Document, DevelopParameters Parameters, DevelopCrop? Crop)> EncodedDeveloped { get; } = [];

    public Task<ClipboardPayload> EncodeDevelopedAsync(
        DocumentId documentId,
        DevelopParameters parameters,
        DevelopCrop? crop,
        CancellationToken ct
    )
    {
        EncodedDeveloped.Add((documentId, parameters, crop));
        return EncodeFailure is not null ? Task.FromException<ClipboardPayload>(EncodeFailure) : Task.FromResult(Payload);
    }

    public static TileSurface Surface(int width, int height) =>
        TileSurface.CreateUniform(new SizeI(width, height), TileFormat.Bgra8, 0);
}
