using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>What bones have done to a mesh since its rest: each has turned about joints, and what hangs on it with it.</summary>
[Experimental("DRMODEL001")]
internal sealed class BonePose
{
    // Two joints nearer than this share of a metre have no direction between them.
    private const double Together = 1e-7;

    private readonly PolygonSkin _skin;
    private readonly int[] _order;
    private readonly DoubleTurn[] _turns;
    private readonly Double3[] _shifts;

    public BonePose(PolygonSkin skin)
    {
        _skin = skin;
        _order = PolygonSkin.ParentsFirst(skin.Bones);
        _turns = [.. skin.Bones.Select(_ => new DoubleTurn(0, 0, 0, 1))];
        _shifts = new Double3[_turns.Length];
    }

    public static PolygonMesh Pose(PolygonMesh mesh, PoseStep step, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        PolygonClip.NeedNone(mesh);
        var pose = new BonePose(mesh.Skin ?? throw new MalformedFileException(PolygonSkin.None));
        foreach (PolygonAim aim in step.Aims)
            pose.Aim(aim);
        foreach (PolygonTurn turn in step.Turns)
            pose.Turn(turn);
        PolygonMesh posed = pose.Of(mesh, cancellationToken);
        return step.Rest ? posed : posed.With(skin: mesh.Skin);
    }

    /// <summary>Where a bone's joint is now.</summary>
    public Double3 Place(int bone) => Moved(bone, new Double3(_skin.Bones[bone].Place));

    public void Turn(PolygonTurn turn) =>
        Turn(
            _skin.Number(turn.Bone),
            turn.About is Vector3 way
                ? DoubleTurn.About(new Double3(way).Unit(), turn.Degrees)
                : DoubleTurn.About(turn.Axis, turn.Degrees)
        );

    public void Aim(PolygonAim aim)
    {
        int bone = _skin.Number(aim.Bone);
        Double3 joint = Place(bone);
        bool[] under = Under(bone);
        Double3 middle = default;
        foreach (string name in aim.With)
        {
            int other = _skin.Number(name);
            if (other == bone || !under[other])
                throw new MalformedFileException($"'{name}' does not hang on '{aim.Bone}', so that cannot be aimed with it");
            middle += Place(other) * (1.0 / aim.With.Count);
        }

        Double3 line = middle - joint;
        var to = new Double3(aim.To);
        if (!(Double3.Dot(line, line) > Together * Together) || !(Double3.Dot(to, to) > 0))
            throw new MalformedFileException($"'{aim.Bone}' has no direction: what it is aimed with lies on its joint");
        Turn(bone, DoubleTurn.Between(line.Unit(), to.Unit()));
    }

    /// <summary>The mesh as it stands now, points, normals and bones, with that as its rest.</summary>
    public PolygonMesh Of(PolygonMesh mesh, CancellationToken cancellationToken)
    {
        var points = new Vector3[mesh.Points.Length];
        ReadOnlySpan<JointInfluences> weights = _skin.Weights.Span;
        for (int i = 0; i < points.Length; i++)
        {
            if ((i & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            points[i] = Blend(weights[i], new Double3(mesh.Points.Span[i]), Moved).ToSingle();
            Near(points[i]);
        }

        var normals = new Vector3[mesh.Normals.Length];
        for (int i = 0; i < normals.Length; i++)
        {
            if ((i & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var normal = new Double3(mesh.Normals.Span[i]);
            Double3 turned = Blend(weights[mesh.Corners.Span[i]], normal, (bone, v) => _turns[bone].Turned(v)).Unit();
            normals[i] = turned == default ? mesh.Normals.Span[i] : turned.ToSingle();
        }

        int number = 0;
        return mesh.With(
            points: points,
            normals: normals,
            skin: _skin.With(bone =>
            {
                Vector3 place = Place(number).ToSingle();
                Near(place);
                DoubleTurn turn = _turns[number++] * (DoubleTurn.Of(bone.Turn) ?? new DoubleTurn(0, 0, 0, 1));
                return bone with { Place = place, Turn = Quaternion.Normalize(turn.ToSingle()) };
            })
        );

        static void Near(Vector3 place)
        {
            Vector3 far = Vector3.Abs(place);
            if (!(MathF.Max(far.X, MathF.Max(far.Y, far.Z)) <= PolygonMeshFile.Largest))
                throw new ModelLimitExceededException(
                    $"posed so the mesh reaches farther out than {PolygonMeshFile.Largest} metres"
                );
        }
    }

    private static Double3 Blend(JointInfluences at, Double3 v, Func<int, Double3, Double3> moved)
    {
        Double3 sum = default;
        double all = 0;
        foreach ((int bone, float weight) in PolygonSkin.Of(at))
        {
            if (weight <= 0)
                continue;
            sum += moved(bone, v) * weight;
            all += weight;
        }

        return all > 0 ? sum * (1 / all) : v;
    }

    private Double3 Moved(int bone, Double3 v) => _turns[bone].Turned(v) + _shifts[bone];

    private void Turn(int bone, DoubleTurn turn)
    {
        Double3 joint = Place(bone);
        bool[] under = Under(bone);
        for (int i = 0; i < under.Length; i++)
        {
            if (!under[i])
                continue;
            _turns[i] = turn * _turns[i];
            _shifts[i] = turn.Turned(_shifts[i] - joint) + joint;
        }
    }

    /// <summary>The bone and all that hang on it.</summary>
    private bool[] Under(int bone) => _skin.Under([bone], _order);
}
