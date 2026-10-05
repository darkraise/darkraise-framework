using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Ops.Paint;

public enum BrushToolKind : byte
{
    Brush,
    Pencil,
    Eraser,
    CloneStamp,
    HealingBrush,
    SpotHeal,
    Dodge,
    Burn,
    Sponge,
}

public enum PointerKind : byte
{
    Mouse,
    Pen,
    PenEraser,
}

public readonly record struct StrokePoint(
    PointD DocumentPoint,
    float Pressure,
    [property: SuppressMessage(
        "Naming",
        "CA1720:Identifier contains type name",
        Justification = "Pointer names a pointing input device (mouse/pen/touch), per the doc 00/05/08 "
            + "public API sketch — not the native pointer type CA1720 guards against."
    )]
    [param: SuppressMessage(
        "Naming",
        "CA1720:Identifier contains type name",
        Justification = "Pointer names a pointing input device (mouse/pen/touch), per the doc 00/05/08 "
            + "public API sketch — not the native pointer type CA1720 guards against."
    )]
        PointerKind Pointer,
    long TimestampUs
);

// FR-TOOL-04 seam: pressure-to-size/opacity/flow response curve. Null in v1 — no pen input yet.
public sealed record BrushDynamics;

public sealed record BrushParameters
{
    public double DiameterPx { get; init; }
    public float Hardness { get; init; }
    public float SpacingFraction { get; init; } = 0.25f;
    public float Opacity { get; init; }
    public float Flow { get; init; }
    public float Stabilization { get; init; }
    public BrushDynamics? Dynamics { get; init; }
}

public readonly record struct Dab(PointD Center, float Radius, float Flow, float TipHardness);
