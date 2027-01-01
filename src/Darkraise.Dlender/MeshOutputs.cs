using Darkraise.Models.Polygons;

namespace Darkraise.Dlender;

/// <summary>The files <c>dlender mesh</c> is asked to write of one mesh, by their options; null for each that is not asked for.</summary>
/// <param name="Mesh">The mesh as a mesh file again.</param>
/// <param name="Fbx">The mesh as FBX.</param>
/// <param name="Glb">The mesh as GLB.</param>
/// <param name="Clips">What the files of the clips are named after; it is none itself.</param>
/// <param name="IsHumanoid">Whether those are for a Humanoid of Unity.</param>
/// <param name="Picture">The picture, or what those of the views are named after.</param>
/// <param name="Colour">The baked picture of the colours.</param>
/// <param name="Normals">The baked normal map.</param>
/// <param name="Mask">Where the baked pictures hold something.</param>
internal sealed record MeshOutputs(
    string? Mesh,
    string? Fbx,
    string? Glb,
    string? Clips,
    bool IsHumanoid,
    string? Picture,
    string? Colour,
    string? Normals,
    string? Mask
)
{
    /// <summary>Whether something is asked for that the step bake makes.</summary>
    public bool IsBaked => (Colour ?? Normals ?? Mask) is not null;

    /// <summary>All paths as they were typed.</summary>
    public IEnumerable<string> All => new[] { Mesh, Fbx, Glb, Clips, Picture, Colour, Normals, Mask }.OfType<string>();

    public static MeshOutputs Of(Arguments arguments) =>
        new(
            arguments.Text("--out-mesh"),
            arguments.Text("--fbx"),
            arguments.Text("--glb"),
            arguments.Text("--clips"),
            arguments.Flag("--humanoid"),
            arguments.Text("--picture"),
            arguments.Text("--colour"),
            arguments.Text("--normals"),
            arguments.Text("--mask")
        );

    /// <summary>The same files for a variant, whose name stands behind that of each.</summary>
    public MeshOutputs Of(string variant)
    {
        return new MeshOutputs(
            Named(Mesh),
            Named(Fbx),
            Named(Glb),
            Named(Clips),
            IsHumanoid,
            Named(Picture),
            Named(Colour),
            Named(Normals),
            Named(Mask)
        );

        string? Named(string? path) => path is null ? null : OutputFiles.PathOf(path, variant);
    }

    /// <summary>The whole paths of the files that are written; those of the clips are known only after the steps.</summary>
    /// <param name="views">The views of the file.</param>
    public IEnumerable<string> Targets(IReadOnlyList<PolygonView> views)
    {
        IEnumerable<string> pictures =
            Picture is null ? []
            : views.Count == 0 ? [Picture]
            : views.SelectMany(view => view.ShotNames).Select(PictureOf);
        return new[] { Mesh, Fbx, Glb, Colour, Normals, Mask }.OfType<string>().Concat(pictures).Select(Path.GetFullPath);
    }

    /// <summary>The path of one of the views' pictures.</summary>
    public string PictureOf(string shot) => OutputFiles.PathOf(Path.GetFullPath(Picture!), shot);
}
