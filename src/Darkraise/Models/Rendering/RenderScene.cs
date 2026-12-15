using System.Numerics;

namespace Darkraise.Models.Rendering;

/// <summary>
/// What a model prepared by <see cref="SoftwareRenderer"/> draws, read-only, for another renderer to draw the same
/// scene: every drawn instance of every primitive in model space, its vertices in parallel arrays, its triangles in
/// batches that share a material, and the materials with their decoded textures.
/// </summary>
public sealed class RenderScene
{
    private readonly SoftwareScene _scene;

    private RenderScene(SoftwareScene scene) => _scene = scene;

    /// <summary>The scene of <paramref name="model"/>, which <see cref="SoftwareRenderer"/> prepared.</summary>
    /// <param name="model">A model the software renderer prepared; the view is valid while it is.</param>
    /// <exception cref="ArgumentException">Another renderer prepared <paramref name="model"/>.</exception>
    public static RenderScene Of(IPreparedModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model is SoftwareScene scene
            ? new RenderScene(scene)
            : throw new ArgumentException("The model was not prepared by the software renderer.", nameof(model));
    }

    /// <summary>
    /// A number that grows each time a pose moved the vertices: while it is the same, <see cref="Positions"/>,
    /// <see cref="Normals"/> and <see cref="Tangents"/> are what they were.
    /// </summary>
    public int PoseVersion => _scene.PoseVersion;

    /// <summary>What a GPU needs to skin and morph this scene itself, or null for a scene with no pose.</summary>
    public ScenePose? GpuPose() => _scene.GpuPose();

    /// <summary>The vertices' positions in model space.</summary>
    public ReadOnlyMemory<Vector3> Positions => _scene.Positions;

    /// <summary>The vertices' unit normals in model space; zero where the batch has none.</summary>
    public ReadOnlyMemory<Vector3> Normals => _scene.Normals;

    /// <summary>The vertices' unit tangents in model space and the bitangent's sign in W; zero where the batch has none.</summary>
    public ReadOnlyMemory<Vector4> Tangents => _scene.Tangents;

    /// <summary>The vertices' first texture coordinates.</summary>
    public ReadOnlyMemory<Vector2> TexCoords0 => _scene.TexCoords0;

    /// <summary>The vertices' second texture coordinates.</summary>
    public ReadOnlyMemory<Vector2> TexCoords1 => _scene.TexCoords1;

    /// <summary>The vertices' linear colours; white where the batch has none.</summary>
    public ReadOnlyMemory<Vector4> Colors => _scene.Colors;

    /// <summary>Three vertex indices per triangle, front faces counter-clockwise, in drawing order.</summary>
    public ReadOnlyMemory<int> Indices => _scene.Indices;

    /// <summary>The triangles' batches, in drawing order.</summary>
    public IReadOnlyList<SceneBatch> Batches => _scene.Batches;

    /// <summary>The model's materials, then the default material, which batches without a material use.</summary>
    public IReadOnlyList<SceneMaterial> Materials => _scene.Materials;
}
