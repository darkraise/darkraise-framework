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

    /// <summary>What each <see cref="CheckStep"/> so far has found.</summary>
    public IReadOnlyList<ClipCheck> Checks => Checked;

    /// <summary>What the steps so far have to say, such as a bone that is gone and that a clip moved.</summary>
    public IReadOnlyList<string> Notes => Told;

    internal List<string> Told { get; } = [];

    internal List<ClipCheck> Checked { get; } = [];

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
                Mesh = Reached(Mesh);
            if (!ReferenceEquals(before.Clips, Mesh.Clips))
                Hold(Mesh);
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

    /// <summary>
    /// Holds what a step has made to the places a file may have, whichever step it was; the next ones rely on it. A point that
    /// rounding alone has put past the last of them goes back onto it.
    /// </summary>
    private static PolygonMesh Reached(PolygonMesh mesh)
    {
        // Four of the steps that single precision has there.
        const float Rounded = PolygonMeshFile.Largest + 0.25f;
        bool isPast = false;
        foreach (Vector3 point in mesh.Points.Span)
        {
            Vector3 far = Vector3.Abs(point);
            float farthest = MathF.Max(far.X, MathF.Max(far.Y, far.Z));
            isPast |= farthest > PolygonMeshFile.Largest;
            if (!(farthest <= Rounded))
                Hold(point, "a point");
        }

        if (isPast)
        {
            var most = new Vector3(PolygonMeshFile.Largest);
            mesh = mesh.With(points: Array.ConvertAll(mesh.Points.ToArray(), point => Vector3.Clamp(point, -most, most)));
        }

        foreach (PolygonNode node in mesh.Nodes)
            Hold(node.Place, $"the node '{node.Name}'");
        foreach (PolygonBone bone in mesh.Skin?.Bones ?? [])
            Hold(bone.Place, $"the bone '{bone.Name}'");
        return mesh;

        static void Hold(Vector3 place, string what)
        {
            Vector3 far = Vector3.Abs(place);
            if (!(MathF.Max(far.X, MathF.Max(far.Y, far.Z)) <= PolygonMeshFile.Largest))
                throw new ModelLimitExceededException($"{what} would lie farther out than {PolygonMeshFile.Largest} metres");
        }
    }

    /// <summary>Holds the clips to what a file may have of them.</summary>
    private static void Hold(PolygonMesh mesh)
    {
        foreach (PolygonClip clip in mesh.Clips)
        {
            foreach (PolygonMotion motion in clip.Motions)
            {
                if (motion.WrongFrame() is (int frame, string what))
                    throw new ModelLimitExceededException(
                        $"the clip '{clip.Name}' would have the bone '{mesh.Skin!.Bones[motion.Bone].Name}' in frame {frame} {what}"
                    );
            }
        }
    }

    internal void Keep(string name)
    {
        if (!_kept.ContainsKey(name) && _kept.Count >= Limits.MaxKept)
            throw new ModelLimitExceededException($"{_kept.Count + 1} meshes are to be kept, allowed are {Limits.MaxKept}");
        _kept[name] = Mesh;
    }
}
