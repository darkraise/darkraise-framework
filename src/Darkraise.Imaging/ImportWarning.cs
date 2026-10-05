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
}

public sealed record ImportWarning(
    ImportWarningKind Kind,
    string Message,
    string? LayerName = null
);
