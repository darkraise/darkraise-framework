namespace Darkraise.Models;

/// <summary>
/// The morph target weights a model is drawn with: one array of weights per mesh, or none for a mesh drawn at its rest
/// weights. Every change raises <see cref="Version"/>, by which a renderer tells that the weights it last applied are
/// stale.
/// </summary>
public sealed class ModelMorphWeights
{
    private float[]?[] _weights = [];

    /// <summary>A number that grows with every change made through <see cref="Set"/> or <see cref="SetByName"/>.</summary>
    public int Version { get; private set; }

    /// <summary>
    /// The weights of a mesh, one per morph target, or null when none were set: the mesh is then drawn at its rest
    /// weights. The array is the one kept: change it through <see cref="Set"/>, which raises <see cref="Version"/>.
    /// </summary>
    /// <param name="mesh">The mesh's index in <see cref="Model.Meshes"/>.</param>
    public float[]? this[int mesh] => (uint)mesh < (uint)_weights.Length ? _weights[mesh] : null;

    /// <summary>The weights of every mesh with morph targets, at the meshes' rest weights.</summary>
    /// <param name="model">The model.</param>
    public static ModelMorphWeights FromRest(Model model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var result = new ModelMorphWeights { _weights = new float[]?[model.Meshes.Count] };
        for (int m = 0; m < model.Meshes.Count; m++)
        {
            ModelMesh mesh = model.Meshes[m];
            if (mesh.TargetCount == 0)
                continue;
            var weights = new float[mesh.TargetCount];
            ModelPose.RestWeights(mesh, weights);
            result._weights[m] = weights;
        }

        return result;
    }

    /// <summary>Sets the weights of a mesh, one per morph target; a target past them has weight 0.</summary>
    /// <param name="mesh">The mesh's index in <see cref="Model.Meshes"/>.</param>
    /// <param name="weights">The weights, which are copied.</param>
    public void Set(int mesh, ReadOnlySpan<float> weights)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(mesh);
        if (mesh >= _weights.Length)
            Array.Resize(ref _weights, mesh + 1);
        if (_weights[mesh] is { } kept && kept.Length == weights.Length)
            weights.CopyTo(kept);
        else
            _weights[mesh] = weights.ToArray();
        Version++;
    }

    /// <summary>
    /// Sets the weight of the morph target named <paramref name="targetName"/> on every mesh that names it; a mesh
    /// whose weights were not set starts from its rest weights.
    /// </summary>
    /// <param name="model">The model whose meshes name their targets.</param>
    /// <param name="targetName">The target's name, compared exactly.</param>
    /// <param name="weight">The weight.</param>
    /// <returns>The number of meshes that name the target.</returns>
    public int SetByName(Model model, string targetName, float weight)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(targetName);
        int matched = 0;
        for (int m = 0; m < model.Meshes.Count; m++)
        {
            ModelMesh mesh = model.Meshes[m];
            int target = mesh.TargetIndex(targetName);
            if (target < 0 || target >= mesh.TargetCount)
                continue;
            if (m >= _weights.Length)
                Array.Resize(ref _weights, model.Meshes.Count);
            if (_weights[m] is not { } weights || weights.Length < mesh.TargetCount)
            {
                var grown = new float[mesh.TargetCount];
                ModelPose.RestWeights(mesh, grown);
                _weights[m]?.CopyTo(grown, 0);
                _weights[m] = weights = grown;
            }

            weights[target] = weight;
            matched++;
        }

        if (matched > 0)
            Version++;
        return matched;
    }
}
