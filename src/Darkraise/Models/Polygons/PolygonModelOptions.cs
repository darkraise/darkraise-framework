using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Models.Polygons;

/// <summary>How <see cref="PolygonModel"/> opens a model.</summary>
[Experimental("DRMODEL001")]
public sealed record PolygonModelOptions
{
    /// <summary>
    /// Whether each vertex of the model stays a point of its own, also where several lie on one place, until a
    /// <see cref="WeldStep"/> joins them. A model's vertices lie apart along the borders of its texture, so its pieces are then
    /// those of the texture and not of the shape.
    /// </summary>
    public bool Apart { get; init; }

    /// <summary>
    /// Whether vertices on one place stay points of their own where the bones bend them otherwise, as where two joints of a
    /// finger meet. Without it such a point goes with the mean of their weights.
    /// </summary>
    public bool ApartByWeights { get; init; }

    /// <summary>The meshes of the model that stay out, each by the name of its node or its own.</summary>
    public IReadOnlyList<string> Leave { get; init; } = [];

    /// <summary>
    /// The clips of the model that come along, each by its name, or <c>*</c> for all; none when empty. A clip is taken in frames,
    /// as many a second as <see cref="ModelAnimation.FramesPerSecond"/> says, from its first key to its last.
    /// </summary>
    public IReadOnlyList<string> Clips { get; init; } = [];
}
