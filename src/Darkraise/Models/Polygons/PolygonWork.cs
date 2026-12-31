using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>A mesh under work: it goes from step to step, and what <see cref="KeepStep"/> keeps waits for a later one.</summary>
/// <param name="mesh">The mesh to begin with.</param>
/// <param name="limits">The limits to hold; <see cref="PolygonLimits.Default"/> when null.</param>
[Experimental("DRMODEL001")]
public sealed class PolygonWork(PolygonMesh mesh, PolygonLimits? limits = null)
{
    private readonly Dictionary<string, PolygonMesh> _kept = new(StringComparer.Ordinal);
    private int _done;

    /// <summary>The mesh as the steps so far have made it.</summary>
    public PolygonMesh Mesh { get; internal set; } = mesh;

    /// <summary>The meshes that were kept, by their names.</summary>
    public IReadOnlyDictionary<string, PolygonMesh> Kept => _kept;

    /// <summary>The pictures the last <see cref="BakeStep"/> made, or null.</summary>
    public BakedPictures? Baked { get; internal set; }

    /// <summary>
    /// After a <see cref="BonesStep"/> the largest share each bone has of the weight of a piece, 0 to 1, or null when there was
    /// none. A bone that no point goes with is not in it.
    /// </summary>
    public IReadOnlyDictionary<string, double>? Carried { get; internal set; }

    internal PolygonLimits Limits { get; } = limits ?? PolygonLimits.Default;

    /// <summary>Does the next step.</summary>
    /// <param name="step">The step.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <exception cref="ModelLimitExceededException">Something would be larger than allowed; the message names the step.</exception>
    /// <exception cref="MalformedFileException">The step cannot be done to this mesh; the message names the step.</exception>
    public void Do(PolygonStep step, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(step);
        try
        {
            PolygonMesh before = Mesh;
            step.Do(this, cancellationToken);
            if (!ReferenceEquals(before, Mesh))
                CheckReach(Mesh);
        }
        catch (ModelLimitExceededException e)
        {
            throw new ModelLimitExceededException($"steps[{_done}]: {step.Name}: {e.Message}");
        }
        catch (MalformedFileException e)
        {
            throw new MalformedFileException($"steps[{_done}]: {step.Name}: {e.Message}", e);
        }

        _done++;
    }

    /// <summary>Holds what a step has made to the places a file may have, whichever step it was; the next ones rely on it.</summary>
    private static void CheckReach(PolygonMesh mesh)
    {
        foreach (Vector3 point in mesh.Points.Span)
            Hold(point, "a point");
        foreach (PolygonNode node in mesh.Nodes)
            Hold(node.Place, $"the node '{node.Name}'");
        foreach (PolygonBone bone in mesh.Skin?.Bones ?? [])
            Hold(bone.Place, $"the bone '{bone.Name}'");

        static void Hold(Vector3 place, string what)
        {
            Vector3 far = Vector3.Abs(place);
            if (!(MathF.Max(far.X, MathF.Max(far.Y, far.Z)) <= PolygonMeshFile.Largest))
                throw new ModelLimitExceededException($"{what} would lie farther out than {PolygonMeshFile.Largest} metres");
        }
    }

    internal void Keep(string name)
    {
        if (!_kept.ContainsKey(name) && _kept.Count >= Limits.MaxKept)
            throw new ModelLimitExceededException($"{_kept.Count + 1} meshes are to be kept, allowed are {Limits.MaxKept}");
        _kept[name] = Mesh;
    }
}
