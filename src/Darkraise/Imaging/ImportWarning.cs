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
}

public sealed record ImportWarning(ImportWarningKind Kind, string Message, string? LayerName = null);
