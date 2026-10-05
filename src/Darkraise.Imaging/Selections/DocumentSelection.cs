using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections;

public enum SelectionCombineMode : byte
{
    Replace,
    Add,
    Subtract,
    Intersect,
}

public sealed class SelectionState
{
    public static SelectionState None { get; } = new(isActive: false, mask: null, default, 0);

    private SelectionState(bool isActive, MaskSurface? mask, RectI bounds, ulong version)
    {
        IsActive = isActive;
        _mask = mask;
        Bounds = bounds;
        Version = version;
    }

    private readonly MaskSurface? _mask;
    public bool IsActive { get; }
    public MaskSurface Mask => _mask ?? throw new InvalidOperationException("No active selection.");
    public RectI Bounds { get; }
    public ulong Version { get; }

    // A tight-bounds of default(RectI) (IsEmpty) means the mask covers nothing — the caller treats
    // that as a deselect (doc 04 §Selection representation).
    public static SelectionState FromMask(MaskSurface mask, ulong version) =>
        new(isActive: true, mask, MaskCombine.TightBounds(mask), version);
}

// FR-SEL-08 (doc 04 §Quick Mask, v0.34 D92): the mask being painted lives here, beside the live selection,
// and only becomes the selection on exit, so nothing that reads the selection sees a half-painted mask.
public sealed record QuickMaskState(MaskSurface Mask, ColorRgba OverlayColor, float OverlayOpacity);

public sealed record DocumentSelection(
    SelectionState Active,
    MaskSurface? Stored,
    QuickMaskState? QuickMask
)
{
    public static DocumentSelection Empty { get; } = new(SelectionState.None, null, null);
}
