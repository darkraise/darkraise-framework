using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor;

public enum CopyMode : byte
{
    /// <summary>
    /// Maps to ClipboardScope.ActiveLayerInSelection, which copies the layer the caller names. A
    /// DocumentRevision has no active-layer concept of its own (doc 02), so the shell's active layer
    /// travels with the copy call.
    /// </summary>
    ActiveLayer,
    Merged,
}

/// <summary>
/// A decoded clipboard image. <see cref="Decoded"/> is carried through unchanged and its lifetime belongs
/// to the caller: dispose it to perform the single release the engine's ownership contract requires
/// (ClipboardCodec's ClipboardDecodeResult). Adopting the surface into a layer tree is separate engine work.
/// </summary>
public sealed record ClipboardReadResult(
    SizeI? Size,
    bool HasAlpha,
    ImmutableArray<string> FilePaths,
    ClipboardDecodeResult Decoded
) : IDisposable
{
    /// <summary>Forwards to the decode result's guarded, idempotent release, so owning the read owns the surface.</summary>
    public void Dispose() => Decoded.Dispose();
}

public sealed class ClipboardService
{
    public const int MaxAttempts = 5; // doc 12 §Clipboard: bounded retry, 5 x 10 ms
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(10);

    private static readonly ClipboardSourceFormat[] ImagePreference =
    [
        ClipboardSourceFormat.Png,
        ClipboardSourceFormat.DibV5,
        ClipboardSourceFormat.Dib,
        ClipboardSourceFormat.Bitmap,
    ];

    private readonly IClipboardTransport _transport;
    private readonly IClipboardPort _port;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public ClipboardService(
        IClipboardTransport transport,
        IClipboardPort port,
        Func<TimeSpan, CancellationToken, Task>? delay = null
    )
    {
        _transport = transport;
        _port = port;
        _delay = delay ?? ((duration, ct) => Task.Delay(duration, ct));
    }

    /// <summary>
    /// A service over the Windows clipboard and <paramref name="engine"/>'s codecs. <paramref name="ownerWindow"/>
    /// is read each time the clipboard is opened, so a host passes its window's handle as a lambda.
    /// </summary>
    public static ClipboardService Create(EngineRuntime engine, Func<IntPtr> ownerWindow)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(ownerWindow);
        return new ClipboardService(new ClipboardInterop(ownerWindow), new ClipboardCodecAdapter(engine));
    }

    /// <summary>Whether the clipboard holds pixels this application can decode.</summary>
    public bool HasImage() => ImagePreference.Any(AvailableForProbe().Contains);

    /// <summary>
    /// Whether the clipboard holds anything Paste has an answer for, which is a WIDER question than
    /// <see cref="HasImage"/>: copied files are content too. Gating the Paste row on HasImage would grey
    /// it whenever someone had copied a file, and a greyed row reads as "your copy failed" rather than
    /// as "this application cannot paste that yet" — so the row stays live and the command says which
    /// it is.
    /// </summary>
    public bool HasContent()
    {
        var available = AvailableForProbe();
        return ImagePreference.Any(available.Contains) || available.Contains(ClipboardSourceFormat.HdropPaths);
    }

    /// <summary>
    /// Unretried on purpose: this gates a menu row and a keypress, so it must answer at once. A locked
    /// clipboard is not an error for a probe — it reads as "nothing offered" for this one call.
    /// </summary>
    private IReadOnlyList<ClipboardSourceFormat> AvailableForProbe()
    {
        try
        {
            return _transport.AvailableFormats();
        }
        catch (ClipboardBusyException)
        {
            return [];
        }
    }

    public async Task<ClipboardReadResult?> TryReadAsync(CancellationToken ct)
    {
        var (gotFormats, available) = await RetryAsync(_transport.AvailableFormats, ct).ConfigureAwait(false);
        if (!gotFormats)
            return null;

        foreach (var source in ImagePreference)
        {
            if (!available.Contains(source))
                continue;
            var (gotBytes, bytes) = await RetryAsync(() => _transport.ReadBytes(source), ct).ConfigureAwait(false);
            if (!gotBytes)
                return null;
            var decoded = await _port
                .DecodeAsync(new ClipboardPixels(ToCodecFormat(source), bytes, []), ct)
                .ConfigureAwait(false);
            return new ClipboardReadResult(decoded.Surface?.Size, decoded.HasAlpha, decoded.RasterFilePaths, decoded);
        }

        if (!available.Contains(ClipboardSourceFormat.HdropPaths))
            return null;

        var (gotPaths, paths) = await RetryAsync(_transport.ReadPaths, ct).ConfigureAwait(false);
        if (!gotPaths)
            return null;
        var drop = await _port
            .DecodeAsync(new ClipboardPixels(ClipboardFormat.HdropPaths, default, paths), ct)
            .ConfigureAwait(false);
        return new ClipboardReadResult(null, drop.HasAlpha, drop.RasterFilePaths, drop);
    }

    /// <summary>
    /// Size-only probe (doc 12 FR-UI-10's clipboard preset). The decode result never reaches the caller, so
    /// this owns it and performs the release the ownership contract requires. A payload the codec rejects
    /// yields no preset rather than an exception: <see cref="HasImage"/> gates on format presence, never
    /// validity, so garbage bytes behind an advertised format reach the codec, and doc 12 §Error handling
    /// makes that a rejection to surface, not a crash — FileFormatException is the family both decode paths
    /// funnel every payload rejection through, WIC HRESULTs included. An explicit paste uses
    /// <see cref="TryReadAsync"/>, which propagates so the failure can be shown.
    /// </summary>
    public async Task<SizeI?> TryGetImageSizeAsync(CancellationToken ct)
    {
        try
        {
            using var result = await TryReadAsync(ct).ConfigureAwait(false);
            return result?.Size;
        }
        catch (FileFormatException)
        {
            return null;
        }
    }

    public async Task<bool> CopyAsync(DocumentId documentId, CopyMode mode, LayerId? activeLayer, CancellationToken ct)
    {
        var payload = await _port.EncodeAsync(documentId, ToScope(mode), activeLayer, ct).ConfigureAwait(false);
        var (written, _) = await RetryAsync(
                () =>
                {
                    _transport.WriteTransaction(payload);
                    return true;
                },
                ct
            )
            .ConfigureAwait(false);
        return written;
    }

    /// <summary>Puts <paramref name="text"/> on the clipboard; false when it stayed busy through every retry.</summary>
    public async Task<bool> CopyTextAsync(string text, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (written, _) = await RetryAsync(
                () =>
                {
                    _transport.WriteText(text);
                    return true;
                },
                ct
            )
            .ConfigureAwait(false);
        return written;
    }

    /// <summary>The clipboard's text, or null when it holds none or stayed busy through every retry.</summary>
    public async Task<string?> TryReadTextAsync(CancellationToken ct)
    {
        var (read, text) = await RetryAsync(_transport.ReadText, ct).ConfigureAwait(false);
        return read ? text : null;
    }

    /// <summary>Copies what Develop shows for the document (D134), as Copy Merged copies it after Edit in Editor.</summary>
    public async Task<bool> CopyDevelopedAsync(
        DocumentId documentId,
        DevelopParameters parameters,
        DevelopCrop? crop,
        CancellationToken ct
    )
    {
        var payload = await _port.EncodeDevelopedAsync(documentId, parameters, crop, ct).ConfigureAwait(false);
        var (written, _) = await RetryAsync(
                () =>
                {
                    _transport.WriteTransaction(payload);
                    return true;
                },
                ct
            )
            .ConfigureAwait(false);
        return written;
    }

    internal static ClipboardFormat ToCodecFormat(ClipboardSourceFormat source) =>
        source switch
        {
            ClipboardSourceFormat.Png => ClipboardFormat.Png,
            ClipboardSourceFormat.DibV5 or ClipboardSourceFormat.Bitmap => ClipboardFormat.DibV5,
            ClipboardSourceFormat.Dib => ClipboardFormat.Dib,
            ClipboardSourceFormat.HdropPaths => ClipboardFormat.HdropPaths,
            _ => throw new ArgumentOutOfRangeException(nameof(source), source, null),
        };

    internal static ClipboardScope ToScope(CopyMode mode) =>
        mode switch
        {
            CopyMode.ActiveLayer => ClipboardScope.ActiveLayerInSelection,
            CopyMode.Merged => ClipboardScope.MergedInSelection,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };

    private async Task<(bool Ok, T Value)> RetryAsync<T>(Func<T> action, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return (true, action());
            }
            catch (ClipboardBusyException) when (attempt < MaxAttempts)
            {
                await _delay(RetryDelay, ct).ConfigureAwait(false);
            }
            catch (ClipboardBusyException)
            {
                return (false, default!);
            }
        }
    }
}
