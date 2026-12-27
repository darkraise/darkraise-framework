using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>One thing a <see cref="PolygonMeshFile"/> asks to be done to its mesh.</summary>
[Experimental("DRMODEL001")]
public abstract record PolygonStep
{
    private protected PolygonStep() { }

    /// <summary>What a file calls the step.</summary>
    public abstract string Name { get; }

    /// <summary>Does the step.</summary>
    /// <param name="mesh">The mesh, which stays as it is.</param>
    /// <param name="limits">The limits to hold; <see cref="PolygonLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The mesh it makes.</returns>
    /// <exception cref="ModelLimitExceededException">It would be larger than allowed.</exception>
    public abstract PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    );
}

/// <summary>Rounds the mesh: each face becomes one square for each of its corners, on the smooth surface the mesh stands for.</summary>
/// <param name="Levels">How many times.</param>
/// <param name="Clamp">The UV layers whose values are held within 0 to 1 afterwards.</param>
[Experimental("DRMODEL001")]
public sealed record SoftenStep(int Levels, IReadOnlyList<string> Clamp) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "soften";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => Subdivision.Soften(mesh, this, limits, cancellationToken);
}

/// <summary>Evens the normals out, so that folds and coarse faces shade as one gently bent surface.</summary>
/// <param name="Passes">How many times each normal takes in its neighbours'.</param>
/// <param name="Materials">The materials whose faces take part.</param>
/// <param name="Rounded">
/// Whether all normals are then rounded to two angles of 16 bits, as modelling programs keep them; wanted only to get to
/// the last ray the shade that such a program makes.
/// </param>
[Experimental("DRMODEL001")]
public sealed record EvenNormalsStep(int Passes, IReadOnlyList<string> Materials, bool Rounded = false) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "evenNormals";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => NormalSmoothing.Even(mesh, this, cancellationToken);
}

/// <summary>Darkens the first colour layer where the mesh itself stands in the light.</summary>
/// <param name="Rays">How many rays leave each point, spread over the half of the sky it faces.</param>
/// <param name="Distance">How far a ray looks, in metres; what is farther away casts no shade.</param>
/// <param name="Least">The darkest a colour gets.</param>
/// <param name="Rounded">
/// Whether the normals the rays stand on are reckoned in single precision as <see cref="EvenNormalsStep"/> stores them;
/// wanted only to get to the last ray the shade that such a program makes. A point whose faces cancel out, as on a card
/// with two sides, is then often dark even in the open, as it is there.
/// </param>
[Experimental("DRMODEL001")]
public sealed record ShadeStep(int Rays, float Distance, float Least, bool Rounded = false) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "shade";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => RayShade.Shade(mesh, this, limits, cancellationToken);
}

/// <summary>Takes the mesh down to fewer triangles.</summary>
/// <param name="Triangles">The most it should have afterwards; <see cref="PolygonReducer.Reduce"/> says when it has more.</param>
[Experimental("DRMODEL001")]
public sealed record ReduceStep(int Triangles) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "reduce";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => PolygonReducer.Reduce(mesh, this, cancellationToken);
}
