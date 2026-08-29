namespace Darkraise.Win32UI.Layout.Graph;

public sealed record ForceDirectedLayoutOptions
{
    /// <summary>The length an edge's spring is at rest, and the scale the whole drawing takes.</summary>
    public float PreferredEdgeLength { get; init; } = 120f;

    /// <summary>The clear gap two nodes keep once the separation pass has run.</summary>
    public float MinimumNodeDistance { get; init; } = 16f;

    /// <summary>
    /// How hard the drawing is pulled toward its own centre, from 0 (none) to 1. Repulsion alone
    /// lets the leaves of a sparse graph drift arbitrarily far; a little gravity closes the drawing
    /// without deforming the structure the springs found.
    /// </summary>
    public float Compactness { get; init; } = 0.35f;

    /// <summary>Relaxation passes. The schedule cools to zero across however many are run.</summary>
    public int Iterations { get; init; } = 400;

    public LayoutEdgeStyle EdgeStyle { get; init; } = LayoutEdgeStyle.Straight;
}
