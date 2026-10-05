using Darkraise.Imaging;

namespace Darkraise.Imaging.Documents;

public enum LayerOperationError
{
    UnknownLayer,
    ClipGroup,
    PassThroughOnNonGroup,
    ModifyRoot,
    MergeTargetNotBakeable,
    MaskStateInvalid,
    RasterizeUnsupported,
    NotAnAdjustment,
    NotAText,
    NotAShape,
}

public sealed class InvalidLayerOperationException(LayerOperationError reason, string message)
    : ImagingException(message)
{
    public LayerOperationError Reason { get; } = reason;
}

public sealed class LayerLockedException(LayerLocks violated, string message)
    : ImagingException(message)
{
    public LayerLocks Violated { get; } = violated;
}
