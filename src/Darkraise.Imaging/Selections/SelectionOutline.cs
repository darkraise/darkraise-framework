using System.Collections.Immutable;
using System.Numerics;

namespace Darkraise.Imaging.Selections;

// Outline contract (doc 00's ViewportFrameLease.Selection slot, doc 04 §Marching-ants pipeline).
// Immutable and shared across frames — it carries no disposable resources, so a frame lease that
// holds it imposes no lifetime coupling.
public sealed class SelectionOutline
{
    public SelectionOutline(
        ulong selectionVersion,
        ImmutableArray<SelectionPolyline> polylines,
        bool isTruncated
    )
    {
        SelectionVersion = selectionVersion;
        Polylines = polylines;
        IsTruncated = isTruncated;
    }

    public ulong SelectionVersion { get; }
    public ImmutableArray<SelectionPolyline> Polylines { get; } // document-space coordinates
    public bool IsTruncated { get; } // vertex cap hit; a coarser pyramid level was substituted
}

// The engine emits geometry only; the marching-ants dash animation is app-side (Stage 6, FX-06).
// Points are float pairs (System.Numerics.Vector2) so the engine takes no System.Drawing reference.
public readonly record struct SelectionPolyline(ReadOnlyMemory<Vector2> Points, bool IsClosed);
