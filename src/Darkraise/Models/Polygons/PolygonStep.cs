using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Models.Polygons;

/// <summary>One thing a <see cref="PolygonMeshFile"/> asks to be done to its mesh.</summary>
[Experimental("DRMODEL001")]
public abstract record PolygonStep
{
    private protected PolygonStep() { }
}

/// <summary>Rounds the mesh: each face becomes one square for each of its corners, on the smooth surface the mesh stands for.</summary>
/// <param name="Levels">How many times.</param>
/// <param name="Clamp">The UV layers whose values are held within 0 to 1 afterwards.</param>
[Experimental("DRMODEL001")]
public sealed record SoftenStep(int Levels, IReadOnlyList<string> Clamp) : PolygonStep;

/// <summary>Evens the normals out, so that folds and coarse faces shade as one gently bent surface.</summary>
/// <param name="Passes">How many times each normal takes in its neighbours'.</param>
/// <param name="Materials">The materials whose faces take part.</param>
/// <param name="Rounded">
/// Whether all normals are then rounded to two angles of 16 bits, as modelling programs keep them; wanted only to get to
/// the last ray the shade that such a program makes.
/// </param>
[Experimental("DRMODEL001")]
public sealed record EvenNormalsStep(int Passes, IReadOnlyList<string> Materials, bool Rounded = false) : PolygonStep;

/// <summary>Darkens the first colour layer where the mesh itself stands in the light.</summary>
/// <param name="Rays">How many rays leave each point, spread over the half of the sky it faces.</param>
/// <param name="Distance">How far a ray looks, in metres; what is farther away casts no shade.</param>
/// <param name="Least">The darkest a colour gets.</param>
[Experimental("DRMODEL001")]
public sealed record ShadeStep(int Rays, float Distance, float Least) : PolygonStep;

/// <summary>Takes the mesh down to fewer triangles.</summary>
/// <param name="Triangles">The most it may have afterwards.</param>
[Experimental("DRMODEL001")]
public sealed record ReduceStep(int Triangles) : PolygonStep;
