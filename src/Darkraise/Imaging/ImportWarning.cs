namespace Darkraise.Imaging;

public enum ImportWarningKind
{
    LayerRasterized,
    LayerPlaceholder,
    TierTwoBlendMode,
    UnknownLayerKind,
    UnknownParameterKind,
    UnknownFillKind,
    MissingFont,
    FirstFrameOnly,
    ProfileDiscarded,
    CompositeFallback,
    DevelopSourceMissing,
    DevelopSourceChanged,
    CameraProfileMissing,
    SliceDropped,

    /// <summary>The codec recovered from truncated or corrupt data; the message is the decode warning's <c>code: message</c>.</summary>
    RecoveredCorruptData,

    /// <summary>
    /// The file's embedded profile cannot be a document's working profile (a gray, CMYK, Lab, XYZ or lookup-table RGB
    /// profile), so its pixels were converted through it into sRGB; the message names the profile.
    /// </summary>
    ProfileConverted,

    /// <summary>
    /// The metadata module dropped or doubted a block of the file (it did not parse, passed a limit, or disagreed with
    /// another source of the same value), so the document carries that block as stored or not at all; the message is
    /// <c>&lt;kind&gt; at &lt;offset&gt;: &lt;cause&gt;</c>. When the module could not read the file's metadata at all,
    /// the document keeps the decoder's blocks and the message is <c>Container: &lt;cause&gt;</c>. A damaged EXIF, XMP or
    /// IPTC entry of a <c>.dfp</c> is left out of the document, and the message is a sentence that names the block.
    /// </summary>
    MetadataUnreadable,

    /// <summary>
    /// The document names a network path, or one of a device, for the camera raw file it was developed from, and
    /// <see cref="EngineOptions.CheckNetworkDevelopSources"/> is off, so nothing looked for the file: whether it is missing
    /// or changed is not known. The message names the path.
    /// </summary>
    DevelopSourceNotChecked,
}

public sealed record ImportWarning(ImportWarningKind Kind, string Message, string? LayerName = null);
