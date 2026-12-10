namespace Darkraise.Imaging.Metadata;

/// <summary>Where a file keeps an embedded thumbnail or preview.</summary>
public enum ThumbnailSource
{
    /// <summary>The JPEG thumbnail of the EXIF block's IFD1 (<c>JPEGInterchangeFormat</c>).</summary>
    ExifIfd1,

    /// <summary>A JPEG preview a raw file keeps in one of its own IFDs.</summary>
    PreviewIfd,

    /// <summary>A HEIF or AVIF item referenced from the primary item by <c>thmb</c>.</summary>
    HeifThumbnailItem,

    /// <summary>A raw file's embedded full-size JPEG (<c>JpgFromRaw</c>).</summary>
    JpgFromRaw,
}
