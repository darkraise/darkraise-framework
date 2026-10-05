using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Ops.Paint;

public enum PaintTargetKind : byte
{
    LayerPixels,
    LayerMask,
    AlphaChannel,
    SelectionMask,
}

// doc 05 §Targets. Layer is null/ignored for SelectionMask (document state, doc 04 Quick Mask);
// Channel names an alpha channel only for AlphaChannel. v1 implements LayerPixels fully; the mask,
// alpha-channel, and selection-mask kinds are validated seams rejected until their stages land.
public readonly record struct PaintTarget(
    LayerId? Layer,
    PaintTargetKind Kind,
    ChannelId? Channel = null
);

// A single stroke configuration for the shared brush/pencil/eraser session (doc 05 §Stroke tools).
// Not an InteractiveDescriptor itself (that is a readonly record struct); it yields one via
// ToInteractiveDescriptor for Document.BeginInteractive, with ordered point-queue coalescing so no
// stroke point is dropped (doc 05 §Stroke pipeline).
public sealed record BrushStrokeDescriptor
{
    public required BrushToolKind Tool { get; init; }
    public required BrushParameters Brush { get; init; }
    public required PaintTarget Target { get; init; }
    public ColorRgba Foreground { get; init; }
    public ColorRgba Background { get; init; } // eraser-under-transparency-lock, presets

    // Required when Tool is CloneStamp or HealingBrush (doc 05 §Stroke tools). Named CloneOptions rather than the
    // brief's sketch of `Clone` — records disallow a member literally named Clone (CS8859: it collides
    // with the compiler-synthesized clone used by `with` expressions).
    public CloneOptions? CloneOptions { get; init; }

    internal string DisplayName =>
        Tool switch
        {
            BrushToolKind.Brush => "Brush",
            BrushToolKind.Pencil => "Pencil",
            BrushToolKind.Eraser => "Eraser",
            BrushToolKind.CloneStamp => "Clone Stamp",
            BrushToolKind.HealingBrush => "Healing Brush",
            _ => "Stroke",
        };

    internal InteractiveDescriptor ToInteractiveDescriptor() =>
        new(DisplayName, InteractiveCoalescing.PointQueue);
}
