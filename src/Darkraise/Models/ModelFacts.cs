using Darkraise.Models.Rendering;

namespace Darkraise.Models;

/// <summary>What a model holds, counted over its scene as drawn: a mesh used by two nodes counts twice.</summary>
/// <param name="Vertices">The positions of every drawn primitive.</param>
/// <param name="Triangles">The triangles of every drawn primitive, as the renderer counts them.</param>
/// <param name="Materials">The model's materials.</param>
/// <param name="Textures">The model's textures.</param>
/// <param name="Bounds">The world box of the drawn scene in its rest pose (skinned meshes placed by their joints); empty when nothing is drawn.</param>
public sealed record ModelFacts(long Vertices, long Triangles, int Materials, int Textures, ModelBounds Bounds)
{
    /// <summary>The bones: the distinct joint nodes of every skin.</summary>
    public int Bones { get; init; }

    /// <summary>Counts <paramref name="model"/>.</summary>
    /// <param name="model">The model.</param>
    /// <param name="cancellationToken">Cancels the count.</param>
    /// <returns>The facts.</returns>
    public static ModelFacts Of(Model model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        long vertices = 0;
        long triangles = 0;
        foreach ((_, ModelMesh mesh, _) in ModelScene.Instances(model, cancellationToken))
        {
            foreach (MeshPrimitive primitive in mesh.Primitives)
            {
                int count = primitive.Indices.Length / 3;
                if (count == 0)
                    continue;
                triangles += count;
                vertices += primitive.Positions.Length;
            }
        }

        // A skinned mesh is placed by its joints, not by its node: the rest pose is what is drawn before a clip plays.
        ModelBounds bounds = Editing.ModelGeometry.Bounds(model);
        return new ModelFacts(vertices, triangles, model.Materials.Count, model.Textures.Count, bounds)
        {
            Bones = model.Skins.SelectMany(skin => skin.Joints).Distinct().Count(),
        };
    }
}
