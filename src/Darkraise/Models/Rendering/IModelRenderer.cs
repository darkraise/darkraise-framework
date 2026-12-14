using System.Numerics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Models.Rendering;

/// <summary>Draws models from a camera into pixel buffers.</summary>
public interface IModelRenderer
{
    /// <summary>Readies <paramref name="model"/> for drawing: its scene in model space, its decoded textures.</summary>
    /// <param name="model">The model; it is not kept.</param>
    /// <param name="cancellationToken">Stops the preparation.</param>
    /// <returns>The prepared model, which only this renderer draws; dispose it when done.</returns>
    IPreparedModel Prepare(Model model, CancellationToken cancellationToken = default);

    /// <summary>Draws <paramref name="model"/> as <paramref name="camera"/> sees it, filling all of <paramref name="target"/>.</summary>
    /// <param name="model">A model this renderer prepared.</param>
    /// <param name="camera">The camera; its aspect is the target's.</param>
    /// <param name="target">A <see cref="PixelFormat.Bgra8"/> buffer, sRGB with straight alpha.</param>
    /// <param name="options">The background and quality.</param>
    /// <param name="cancellationToken">Stops the frame; the target then holds a partial frame.</param>
    void Render(
        IPreparedModel model,
        ModelCamera camera,
        PixelBuffer target,
        RenderOptions options,
        CancellationToken cancellationToken = default
    );
}

/// <summary>A model readied for one renderer.</summary>
public interface IPreparedModel : IDisposable
{
    /// <summary>The bounds of the drawn scene, in model space.</summary>
    ModelBounds Bounds { get; }

    /// <summary>The number of triangles drawn, each instance of a mesh counted.</summary>
    long TriangleCount { get; }

    /// <summary>What the renderer left out while preparing, such as a texture it could not decode, and why.</summary>
    ModelLoadReport Report { get; }

    /// <summary>
    /// Moves the drawn scene to a pose: each mesh follows its node's transform in <paramref name="world"/>, and each
    /// skinned primitive is deformed by its skin's joints instead (<see cref="ModelPose"/>); meshes with morph targets
    /// are drawn at their rest weights. The same as <see cref="Pose(ReadOnlySpan{Matrix4x4}, ModelMorphWeights?)"/>
    /// without weights.
    /// </summary>
    /// <param name="world">One transform per node of the model, from its space to the model's (<see cref="ModelPose.World"/>).</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="world"/> has fewer transforms than the model has nodes.</exception>
    void Pose(ReadOnlySpan<Matrix4x4> world);

    /// <summary>
    /// Moves the drawn scene to a pose and to morph target weights: each primitive with morph targets is first moved by
    /// them, then each mesh follows its node's transform in <paramref name="world"/>, and each skinned primitive is
    /// deformed by its skin's joints instead (<see cref="ModelPose"/>). A model with neither skins, clips nor morph
    /// targets keeps the pose it was prepared in. Nothing is computed again when neither the transforms nor the
    /// weights (<see cref="ModelMorphWeights.Version"/>) changed since the last pose. <see cref="Bounds"/> stays the
    /// rest pose's. Not to be called while the model is being drawn.
    /// </summary>
    /// <param name="world">One transform per node of the model, from its space to the model's (<see cref="ModelPose.World"/>).</param>
    /// <param name="morphs">
    /// The meshes' morph target weights; null, or a mesh it holds no weights for, is drawn at the mesh's rest weights.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="world"/> has fewer transforms than the model has nodes.</exception>
    void Pose(ReadOnlySpan<Matrix4x4> world, ModelMorphWeights? morphs);
}
