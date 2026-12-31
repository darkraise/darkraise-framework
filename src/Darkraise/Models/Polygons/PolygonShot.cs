using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Polygons;

/// <summary>A moment of a clip that a <see cref="PolygonView"/> shows, with or without a camera of its own.</summary>
/// <param name="At">The second of the clip.</param>
[Experimental("DRMODEL001")]
public readonly record struct PolygonMoment(double At)
{
    /// <summary>Where the camera looks and from where, in place of what the view says; null for the view's.</summary>
    public PolygonLook? Look { get; init; }
}

/// <summary>Where a camera looks.</summary>
/// <param name="Centre">The place in the middle of the picture, in the mesh's space.</param>
/// <param name="Turn">As <see cref="PolygonView.Turn"/>.</param>
/// <param name="Up">As <see cref="PolygonView.Up"/>.</param>
/// <param name="Across">How wide the picture is there, in metres.</param>
[Experimental("DRMODEL001")]
public readonly record struct PolygonLook(Vector3 Centre, double Turn, double Up, double Across);

/// <summary>One picture of a <see cref="PolygonView"/>.</summary>
/// <param name="Name">The view's name, and for a moment of a clip its number behind it: "run-0".</param>
/// <param name="Camera">What it is seen with; the picture is square.</param>
/// <param name="Skin">The bones as they stand in it, or null.</param>
/// <param name="World">Where the nodes of <see cref="PolygonView.ModelOf"/> are; empty for one that shows no clip.</param>
[Experimental("DRMODEL001")]
public sealed record PolygonShot(string Name, ModelCamera Camera, PolygonSkin? Skin, ReadOnlyMemory<Matrix4x4> World);

/// <summary>Finds the figure of a view in the moments of its clip.</summary>
[Experimental("DRMODEL001")]
internal sealed class ClipShots
{
    // A moment is a rounded number: the last frame may be asked for by one a little past it.
    private const double Late = 1e-3;

    private readonly PolygonView _view;
    private readonly PolygonMesh _mesh;
    private readonly Model _model;
    private readonly PolygonSkin _skin;

    public ClipShots(PolygonView view, PolygonMesh mesh, Model model)
    {
        (_view, _mesh, _model) = (view, mesh, model);
        _skin = mesh.Skin ?? throw new MalformedFileException(PolygonSkin.None);
        PolygonClip clip = ClipOf(view, mesh);
        for (int i = 0; i < view.Moments.Count; i++)
        {
            double at = view.Moments[i].At;
            if (!(at >= 0) || at > clip.Seconds + Late)
                throw new MalformedFileException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"the view '{view.Name}': moments[{i}] is at {at:0.###} s, but the clip '{clip.Name}' goes from 0 to {clip.Seconds:0.###}"
                    )
                );
        }
    }

    /// <summary>The clip of a view.</summary>
    public static PolygonClip ClipOf(PolygonView view, PolygonMesh mesh) =>
        mesh.Clips.FirstOrDefault(clip => clip.Name == view.Clip)
        ?? throw new MalformedFileException(
            $"the view '{view.Name}': {ModelClips.Unknown(view.Clip!, [.. mesh.Clips.Select(clip => clip.Name)])}"
        );

    public IEnumerable<PolygonShot> All(CancellationToken cancellationToken)
    {
        (Vector3 From, Vector3 To)? all = null;
        // One size for all pictures of the view, or a film of them would swell and shrink.
        if (_view.On.Count == 0 && _view.Box is null && _view.Moments.Any(moment => moment.Look is null))
        {
            foreach (PolygonMoment moment in _view.Moments.Where(moment => moment.Look is null))
            {
                (Vector3 from, Vector3 to) = Posed(moment.At, cancellationToken).Mesh.Bounds();
                all = all is var (low, high) ? (Vector3.Min(low, from), Vector3.Max(high, to)) : (from, to);
            }
        }

        for (int i = 0; i < _view.Moments.Count; i++)
        {
            (PolygonMesh posed, Matrix4x4[] world) = Posed(_view.Moments[i].At, cancellationToken);
            ModelCamera camera = _view.CameraOf(_mesh, posed, all, _view.Moments[i].Look);
            yield return new PolygonShot(
                string.Create(CultureInfo.InvariantCulture, $"{_view.Name}-{i}"),
                camera,
                posed.Skin,
                world
            );
        }
    }

    /// <summary>The mesh as it stands in a moment, and where the nodes of its model are.</summary>
    private (PolygonMesh Mesh, Matrix4x4[] World) Posed(double at, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ModelSkin skin = _model.Skins[0];
        var local = new Matrix4x4[_model.Nodes.Count];
        var world = new Matrix4x4[local.Length];
        var joints = new Matrix4x4[skin.Joints.Count];
        ModelPose.Sample(_model, _model.Animations[0], (float)at, local);
        ModelPose.World(_model, local, world);
        ModelPose.JointMatrices(skin, world, joints);
        var points = new Vector3[_mesh.Points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            Vector3 rest = PolygonMesh.YUp(_mesh.Points.Span[i]);
            Vector3 sum = default;
            float whole = 0;
            foreach ((int bone, float weight) in PolygonSkin.Of(_skin.Weights.Span[i]))
            {
                if (weight <= 0)
                    continue;
                sum += Vector3.Transform(rest, joints[bone]) * weight;
                whole += weight;
            }

            points[i] = whole > 0 ? PolygonMesh.ZUp(sum / whole) : _mesh.Points.Span[i];
        }

        PolygonBone[] bones =
        [
            .. _skin.Bones.Select((bone, i) => bone with { Place = PolygonMesh.ZUp(world[skin.Joints[i]].Translation) }),
        ];
        return (
            _mesh.With(
                points: points,
                clips: [],
                skin: new PolygonSkin
                {
                    Bones = bones,
                    Weights = _skin.Weights,
                    Armature = _skin.Armature,
                }
            ),
            world
        );
    }
}
