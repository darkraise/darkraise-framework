using System.Diagnostics.CodeAnalysis;
using System.Numerics;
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

    /// <summary>Does the step to a work's mesh, with what the work has kept.</summary>
    internal virtual void Do(PolygonWork work, CancellationToken cancellationToken) =>
        work.Mesh = Run(work.Mesh, work.Limits, cancellationToken);

    /// <summary>For a step whose faces come back as triangles, which have more corners together than one large face.</summary>
    private protected static void CheckTriangles(PolygonMesh mesh, PolygonLimits? limits) =>
        (limits ?? PolygonLimits.Default).CheckPoints(3L * mesh.TriangleCount, "corners of the triangles");
}

/// <summary>Rounds the mesh: each face becomes one square for each of its corners, on the smooth surface the mesh stands for.</summary>
/// <param name="Levels">How many times.</param>
/// <param name="Clamp">The UV layers whose values are held within 0 to 1 afterwards.</param>
[Experimental("DRMODEL001")]
public sealed record SoftenStep(int Levels, IReadOnlyList<string> Clamp) : PolygonStep
{
    /// <summary>Which edges stay sharp; none when null.</summary>
    public PolygonCreases? Crease { get; init; }

    /// <inheritdoc/>
    public override string Name => "soften";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => Subdivision.Soften(mesh, this, limits, cancellationToken);
}

/// <summary>The edges that stay sharp when a mesh is rounded: those between two faces that meet at a larger angle.</summary>
/// <param name="Angle">The angle between the ways the faces look, in degrees: 0 for a flat sheet, 90 for a cube.</param>
/// <param name="Soft">
/// For edges of which a face on either side has a mark, how sharp they are instead, from 0, not at all, to 1, for ever: a
/// crease between loses its edge within some levels, so that what the levels end on is rounded a little. Of several marks the
/// softest counts.
/// </param>
[Experimental("DRMODEL001")]
public sealed record PolygonCreases(double Angle, IReadOnlyList<KeyValuePair<string, double>> Soft);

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

    internal override void Do(PolygonWork work, CancellationToken cancellationToken)
    {
        if (work.Mesh.Colours.Count == 0)
            throw new MalformedFileException("the mesh has no colour layer to shade");
        base.Do(work, cancellationToken);
    }
}

/// <summary>Takes the mesh down to fewer triangles.</summary>
/// <param name="Triangles">
/// The most it, or its chosen faces, should have afterwards; <see cref="PolygonReducer.Reduce"/> says when they have more. Not
/// looked at beside <see cref="ReduceStep.Share"/>.
/// </param>
[Experimental("DRMODEL001")]
public sealed record ReduceStep(int Triangles) : PolygonStep
{
    /// <summary>The share of its triangles that stays, in place of a number; null for the number.</summary>
    public double? Share { get; init; }

    /// <summary>The mark whose faces alone get fewer, or null for all faces.</summary>
    public string? Only { get; init; }

    /// <summary>A mark whose faces stay as they are, or null for none.</summary>
    public string? But { get; init; }

    /// <summary>The most triangles the whole mesh should have afterwards.</summary>
    /// <param name="mesh">The mesh before the step.</param>
    public int Most(PolygonMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        int may = TrianglesOf(mesh, Chosen(mesh));
        return mesh.TriangleCount - may + Math.Min(may, Wanted(may));
    }

    /// <summary>Which faces may get fewer; null for all.</summary>
    internal bool[]? Chosen(PolygonMesh mesh)
    {
        if (Only is null && But is null)
            return null;
        bool[] chosen = Only is null ? new bool[mesh.Sizes.Length] : mesh.Marked(Only).ToArray();
        if (Only is null)
            Array.Fill(chosen, true);
        if (But is null)
            return chosen;
        ReadOnlySpan<bool> but = mesh.Marked(But).Span;
        for (int face = 0; face < chosen.Length; face++)
            chosen[face] &= !but[face];
        return chosen;
    }

    /// <summary>How many triangles are asked for where there are some.</summary>
    internal int Wanted(int triangles) => Share is double share ? Math.Max(1, (int)(triangles * share)) : Triangles;

    /// <summary>How many triangles the chosen faces have.</summary>
    internal static int TrianglesOf(PolygonMesh mesh, bool[]? chosen)
    {
        if (chosen is null)
            return mesh.TriangleCount;
        int count = 0;
        for (int face = 0; face < chosen.Length; face++)
            count += chosen[face] ? mesh.Sizes.Span[face] - 2 : 0;
        return count;
    }

    /// <inheritdoc/>
    public override string Name => "reduce";

    /// <inheritdoc/>
    public override PolygonMesh Run(PolygonMesh mesh, PolygonLimits? limits = null, CancellationToken cancellationToken = default)
    {
        PolygonMesh less = PolygonReducer.Reduce(mesh, this, cancellationToken);
        (limits ?? PolygonLimits.Default).CheckPoints(less.Corners.Length, "corners of the triangles that are left");
        return less;
    }
}

/// <summary>Turns the mesh about the up axis, with its nodes.</summary>
/// <param name="Degrees">How far, against the clock seen from above.</param>
[Experimental("DRMODEL001")]
public sealed record TurnStep(double Degrees) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "turn";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => PolygonPlacing.Turn(mesh, this, cancellationToken);
}

/// <summary>Scales the mesh to a height and stands it on the floor, its middle over the origin; its nodes go with it.</summary>
/// <param name="Height">The height, in metres.</param>
[Experimental("DRMODEL001")]
public sealed record PlaceStep(float Height) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "place";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => PolygonPlacing.Place(mesh, this, cancellationToken);
}

/// <summary>Joins points that lie close together, and takes the faces that fall together or stand on the same points.</summary>
/// <param name="Share">How close, as a share of the longest side of the box round the mesh; 0 joins only equal places.</param>
/// <param name="Bare">Whether only the shape stays: no UVs, colours and normals, and one plain material.</param>
[Experimental("DRMODEL001")]
public sealed record WeldStep(float Share, bool Bare = false) : PolygonStep
{
    /// <summary>Whether points that become one go to the middle of their places; else all go to the first.</summary>
    public bool Middle { get; init; }

    /// <inheritdoc/>
    public override string Name => "weld";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => PolygonWeld.Weld(mesh, this, cancellationToken);
}

/// <summary>Keeps the mesh as it is now under a name in its <see cref="PolygonWork"/>; the mesh itself goes on unchanged.</summary>
/// <param name="As">The name.</param>
[Experimental("DRMODEL001")]
public sealed record KeepStep(string As) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "keep";

    /// <inheritdoc/>
    public override PolygonMesh Run(PolygonMesh mesh, PolygonLimits? limits = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        cancellationToken.ThrowIfCancellationRequested();
        return mesh;
    }

    internal override void Do(PolygonWork work, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        work.Keep(As);
    }
}

/// <summary>
/// Takes one thing out of a mesh in which several stand in a row on the ground, in any direction: the row is cut at its widest
/// gaps. Pieces of 16 faces or fewer go with the nearest thing.
/// </summary>
/// <param name="Parts">How many things stand there.</param>
/// <param name="Part">Which one stays, from 0; the row is counted towards growing X, or Y where it runs more along Y.</param>
[Experimental("DRMODEL001")]
public sealed record SplitStep(int Parts, int Part) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "split";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => PolygonSplit.Split(mesh, this, cancellationToken);
}

/// <summary>
/// Makes the mesh whole: closes small holes, takes fins and walls inside that hang at an edge of more than two faces, gives
/// surfaces that only touch points of their own, and takes loose scraps. The faces come back as triangles; none that stays is
/// turned over.
/// </summary>
/// <param name="Share">How close points are joined first, as in <see cref="WeldStep"/>.</param>
/// <param name="Hole">The most edges round a hole that is closed, up to 64; below 3 none is.</param>
/// <param name="Piece">Loose pieces of so many triangles or fewer go when they end in the open; closed ones stay.</param>
[Experimental("DRMODEL001")]
public sealed record MendStep(float Share, int Hole, int Piece) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "mend";

    /// <inheritdoc/>
    public override PolygonMesh Run(PolygonMesh mesh, PolygonLimits? limits = null, CancellationToken cancellationToken = default)
    {
        CheckTriangles(mesh, limits);
        PolygonMesh whole = PolygonMend.Mend(mesh, this, cancellationToken);
        CheckTriangles(whole, limits);
        return whole;
    }
}

/// <summary>
/// Turns the faces of every closed piece outwards but those of a hollow, and lets those of an open one agree with each other.
/// </summary>
[Experimental("DRMODEL001")]
public sealed record TurnOutStep : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "turnOut";

    /// <inheritdoc/>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => PolygonFacing.TurnOut(mesh, cancellationToken);
}

/// <summary>
/// Lays the mesh out on one square sheet: it becomes triangles with one UV layer, <c>UVMap</c>, on which no two lie on each
/// other. The layers it had go, and the pictures that lay on them; <see cref="BakeStep"/> makes new ones.
/// </summary>
/// <param name="Size">
/// The side of the sheet in texels, from <see cref="Painting.TextureLayout.LeastSize"/> to
/// <see cref="Painting.TextureLayout.MostSize"/>, a multiple of 4. Pieces lie 8 of them apart at least, or 4
/// when a surface in many crumbs would else leave most of the sheet to gaps.
/// </param>
[Experimental("DRMODEL001")]
public sealed record UnwrapStep(int Size) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "unwrap";

    /// <inheritdoc/>
    public override PolygonMesh Run(PolygonMesh mesh, PolygonLimits? limits = null, CancellationToken cancellationToken = default)
    {
        CheckTriangles(mesh, limits);
        return PolygonUnwrap.Unwrap(mesh, this, cancellationToken);
    }
}

/// <summary>
/// Makes the mesh's pictures from a mesh that was kept before, as <see cref="SurfaceBake"/> does. They become those of its
/// materials, and <see cref="PolygonWork.Baked"/> holds them. The mesh's own colour layers go, for the picture holds those of
/// the other; a mesh without normals gets the other's, with an edge where that has one.
/// </summary>
/// <param name="From">The name <see cref="KeepStep"/> kept the other mesh under.</param>
/// <param name="Size">The side of the pictures in texels.</param>
/// <param name="Margin">How many texels round each piece are filled as its rim is, so that nothing else bleeds in.</param>
/// <param name="Out">How far outside the mesh the look at the other begins, as a share of the mesh's longest side.</param>
/// <param name="In">How far inside it ends.</param>
[Experimental("DRMODEL001")]
public sealed record BakeStep(string From, int Size, int Margin = 8, float Out = 0.013f, float In = 0.02f) : PolygonStep
{
    /// <inheritdoc/>
    public override string Name => "bake";

    /// <summary>Does not work: a mesh alone does not know the one that was kept.</summary>
    /// <exception cref="InvalidOperationException">Always; <see cref="PolygonWork.Do"/> or <see cref="SurfaceBake"/> does it.</exception>
    public override PolygonMesh Run(
        PolygonMesh mesh,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => throw new InvalidOperationException("A bake needs the mesh that was kept: PolygonWork.Do or SurfaceBake.Of does it.");

    internal override void Do(PolygonWork work, CancellationToken cancellationToken)
    {
        if (!work.Kept.TryGetValue(From, out PolygonMesh? source))
            throw new MalformedFileException($"no mesh is kept under the name '{From}'");
        if (work.Mesh.Uvs.Count == 0)
            throw new MalformedFileException("the mesh has no UV layer to bake on; unwrap makes one");
        if (Size > work.Limits.MaxTexels)
            throw new ModelLimitExceededException($"{Size} texels are asked for, allowed are {work.Limits.MaxTexels}");
        source.CheckPictures(work.Limits, cancellationToken);
        (PolygonMesh mesh, BakedPictures baked) = SurfaceBake.Dressed(work.Mesh, source, this, cancellationToken);
        var colour = new PolygonPicture(baked.Colour, TextureSampler.Default);
        var normals = new PolygonPicture(baked.Normals, TextureSampler.Default);
        work.Baked = baked;
        work.Mesh = mesh.With(
            materials:
            [
                .. mesh.Materials.Select(material => new PolygonMaterial(material.Name, Vector3.One)
                {
                    ColourPicture = colour,
                    NormalPicture = normals,
                }),
            ],
            colours: []
        );
    }
}
