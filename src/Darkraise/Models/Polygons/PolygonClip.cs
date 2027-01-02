using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>
/// A clip of a <see cref="PolygonMesh"/>: where its bones are in each frame, in the mesh's space as the bones of its
/// <see cref="PolygonSkin"/> stand there at rest. A bone that has no motion goes along with the one it hangs on.
/// </summary>
/// <param name="Name">Its name, which no other clip of the mesh has.</param>
/// <param name="Rate">How many frames a second it has.</param>
/// <param name="Frames">How many frames it has, one at least; the first is at 0 seconds.</param>
/// <param name="Motions">The bones that move by themselves, each once.</param>
[Experimental("DRMODEL001")]
public sealed record PolygonClip(string Name, double Rate, int Frames, IReadOnlyList<PolygonMotion> Motions)
{
    /// <summary>The fewest frames a second.</summary>
    internal const double LeastRate = 1e-3;

    /// <summary>The most frames a second.</summary>
    internal const double MostRate = 1000;

    /// <summary>What a step says that would change what the clips stand on.</summary>
    internal const string InTheWay =
        "the mesh has clips, which stand on its bones as they are; this has to be done before they are there";

    /// <summary>How long it is: from the first frame to the last.</summary>
    public double Seconds => (Frames - 1) / Rate;

    /// <summary>How many turns and places it holds.</summary>
    internal long BoneFrames => (long)Frames * Motions.Count;

    /// <summary>Refuses a mesh that has clips, for a step that would change what they stand on.</summary>
    internal static void NeedNone(PolygonMesh mesh)
    {
        if (mesh.Clips.Count > 0)
            throw new MalformedFileException(InTheWay);
    }

    /// <summary>What does not fit in it, or null.</summary>
    /// <param name="bones">How many bones the mesh has.</param>
    internal string? Wrong(int bones)
    {
        if (string.IsNullOrEmpty(Name))
            return "has no name";
        if (!(Rate >= LeastRate && Rate <= MostRate))
            return $"has {Rate} frames a second";
        if (Frames < 1)
            return "has no frame";
        bool[] seen = new bool[bones];
        foreach (PolygonMotion motion in Motions)
        {
            if ((uint)motion.Bone >= (uint)bones)
                return $"moves bone {motion.Bone}, which is not there";
            if (seen[motion.Bone])
                return $"moves bone {motion.Bone} twice";
            seen[motion.Bone] = true;
            if (
                motion.Turns.Length != Frames
                || motion.Places.Length != Frames
                || motion.Scales.Length is var n && n != 0 && n != Frames
            )
                return $"has {Frames} frames, and bone {motion.Bone} another number";
            if (motion.WrongFrame() is (int frame, string what))
                return $"has bone {motion.Bone} in frame {frame} {what}";
        }

        return null;
    }
}

/// <summary>What one bone does in a <see cref="PolygonClip"/>.</summary>
/// <param name="Bone">The number of the bone.</param>
/// <param name="Turns">For each frame what takes its own axes to where they point in the mesh's space.</param>
/// <param name="Places">For each frame where its joint is, in the mesh's metres.</param>
[Experimental("DRMODEL001")]
public sealed record PolygonMotion(int Bone, ReadOnlyMemory<Quaternion> Turns, ReadOnlyMemory<Vector3> Places)
{
    /// <summary>For each frame how large it is along its own axes, 1 being its size at rest, or empty when it keeps that.</summary>
    public ReadOnlyMemory<Vector3> Scales { get; init; }

    /// <summary>The first frame that is wrong and what is wrong with it, or null.</summary>
    internal (int Frame, string What)? WrongFrame()
    {
        for (int frame = 0; frame < Turns.Length; frame++)
        {
            if (!(MathF.Abs(Turns.Span[frame].LengthSquared() - 1) <= 0.01f))
                return (frame, "with a turn that is none");
        }

        for (int frame = 0; frame < Places.Length; frame++)
        {
            if (!IsNear(Places.Span[frame]))
                return (frame, "nowhere, or too far out");
        }

        for (int frame = 0; frame < Scales.Length; frame++)
        {
            if (!IsNear(Scales.Span[frame]))
                return (frame, "with a size that is none");
        }

        return null;
    }

    private static bool IsNear(Vector3 v)
    {
        Vector3 far = Vector3.Abs(v);
        return MathF.Max(far.X, MathF.Max(far.Y, far.Z)) <= PolygonMeshFile.Largest;
    }
}

/// <summary>Where every bone of a skin is in the frames of a <see cref="PolygonClip"/>, those without a motion too.</summary>
[Experimental("DRMODEL001")]
internal sealed class ClipFrames
{
    private readonly PolygonSkin _skin;
    private readonly PolygonMotion?[] _motionOf;
    private readonly int[] _order;
    private readonly DoubleTurn[] _rest;
    private readonly (Double3 Place, DoubleTurn Turn)[] _onParent;

    public ClipFrames(PolygonSkin skin, PolygonClip clip)
    {
        _skin = skin;
        _motionOf = new PolygonMotion?[skin.Bones.Count];
        foreach (PolygonMotion motion in clip.Motions)
            _motionOf[motion.Bone] = motion;
        _order = PolygonSkin.ParentsFirst(skin.Bones);
        _rest = skin.Turns();
        _onParent = [.. Enumerable.Range(0, _rest.Length).Select(bone => skin.OnParent(bone, _rest))];
        Places = new Double3[_rest.Length];
        Turns = new DoubleTurn[_rest.Length];
        Scales = new Double3[_rest.Length];
    }

    /// <summary>Where the joint of each bone is in the frame last asked for.</summary>
    public Double3[] Places { get; }

    /// <summary>How each bone is turned there.</summary>
    public DoubleTurn[] Turns { get; }

    /// <summary>How large each bone is there, along its own axes.</summary>
    public Double3[] Scales { get; }

    /// <summary>The turns of the bones at rest.</summary>
    public DoubleTurn[] Rest => _rest;

    /// <summary>The bones, each after the one it hangs on.</summary>
    public IReadOnlyList<int> Order => _order;

    /// <summary>Puts a bone elsewhere in the frame last asked for; what hangs on it stays until it is put too.</summary>
    /// <param name="bone">The bone.</param>
    /// <param name="place">Where it is as its parent sees it, as <see cref="OnParent"/> tells it.</param>
    /// <param name="turn">How it is turned as its parent sees it.</param>
    /// <param name="size">How large it is, as <see cref="Scales"/> has it.</param>
    public void Put(int bone, Double3 place, DoubleTurn turn, Double3 size)
    {
        int parent = _skin.Bones[bone].Parent;
        (Places[bone], Turns[bone], Scales[bone]) =
            parent < 0
                ? (place, turn, size)
                : (Places[parent] + Turns[parent].Turned(Double3.Times(place, Scales[parent])), Turns[parent] * turn, size);
    }

    /// <summary>Finds where the bones are in a frame.</summary>
    public void Take(int frame)
    {
        foreach (int bone in _order)
        {
            if (_motionOf[bone] is PolygonMotion motion)
            {
                Places[bone] = new Double3(motion.Places.Span[frame]);
                Turns[bone] = DoubleTurn.Of(motion.Turns.Span[frame]) ?? new DoubleTurn(0, 0, 0, 1);
                Scales[bone] = motion.Scales.IsEmpty ? new Double3(1, 1, 1) : new Double3(motion.Scales.Span[frame]);
                continue;
            }

            int parent = _skin.Bones[bone].Parent;
            (Double3 place, DoubleTurn turn) = _onParent[bone];
            if (parent < 0)
            {
                (Places[bone], Turns[bone], Scales[bone]) = (place, turn, new Double3(1, 1, 1));
                continue;
            }

            Double3 size = Scales[parent];
            Places[bone] = Places[parent] + Turns[parent].Turned(Double3.Times(place, size));
            Turns[bone] = Turns[parent] * turn;
            Scales[bone] =
                size == new Double3(1, 1, 1) ? size : new Double3(Grown(new(1, 0, 0)), Grown(new(0, 1, 0)), Grown(new(0, 0, 1)));

            double Grown(Double3 axis) => Double3.Times(turn.Turned(axis), size).Length();
        }
    }

    /// <summary>
    /// Where a bone is, how it is turned and how large it is as its parent sees it in the frame last asked for; one without a parent
    /// as the mesh sees it.
    /// </summary>
    public (Double3 Place, DoubleTurn Turn, Double3 Size) OnParent(int bone)
    {
        int parent = _skin.Bones[bone].Parent;
        if (parent < 0)
            return (Places[bone], Turns[bone], Scales[bone]);
        DoubleTurn back = Turns[parent].Back;
        Double3 place = back.Turned(Places[bone] - Places[parent]);
        DoubleTurn turn = back * Turns[bone];
        if (Scales[parent] == new Double3(1, 1, 1))
            return (place, turn, Scales[bone]);
        // What the parent's size does to the bone is taken out of it again; one of no size hides all that hangs on it.
        Double3 size = Scales[parent];
        var less = new Double3(size.X == 0 ? 1 : 1 / size.X, size.Y == 0 ? 1 : 1 / size.Y, size.Z == 0 ? 1 : 1 / size.Z);
        return (
            Double3.Times(place, less),
            turn,
            new Double3(Along(new(Scales[bone].X, 0, 0)), Along(new(0, Scales[bone].Y, 0)), Along(new(0, 0, Scales[bone].Z)))
        );

        double Along(Double3 axis) => Double3.Times(turn.Turned(axis), less).Length();
    }

    /// <summary>Where a point that goes with a bone is in the frame last asked for.</summary>
    /// <param name="bone">The bone.</param>
    /// <param name="rest">Where the point is at rest.</param>
    public Double3 Moved(int bone, Double3 rest) =>
        Places[bone]
        + Turns[bone].Turned(Double3.Times(_rest[bone].Back.Turned(rest - new Double3(_skin.Bones[bone].Place)), Scales[bone]));
}
