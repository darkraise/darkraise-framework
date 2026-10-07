using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Formats;

public enum FileFormat
{
    Dfp,
    Jpeg,
    Png,
    Tiff,
    Bmp,
    Gif,
    WebP,
    Psd,
    OpenRaster,
    CameraRaw,
    Heic,
    Avif,
    JpegXl,

    // A format the engine knows only through a registered plug-in, told apart by IImageCodecPlugin.FormatId.
    Plugin,
}

public enum CodecSource
{
    BuiltIn,
    WicInbox,
    WicStoreExtension,

    /// <summary>Decoded by a host's <see cref="IImageCodecPlugin"/>.</summary>
    Plugin,
}

public enum MetadataPolicy
{
    Preserve,
    StripAll,
}

public readonly record struct SaveResult(long BytesWritten, int TilesWritten, bool WasIncremental);

public sealed class OpenResult
{
    public required Document Document { get; init; }
    public ImmutableArray<ImportWarning> Warnings { get; init; } = [];
}
