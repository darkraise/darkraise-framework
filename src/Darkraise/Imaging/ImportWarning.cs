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
}

public sealed record ImportWarning(ImportWarningKind Kind, string Message, string? LayerName = null);
