using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging;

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
}

public enum CodecSource
{
    BuiltIn,
    WicInbox,
    WicStoreExtension,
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
