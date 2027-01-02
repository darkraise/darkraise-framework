using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Darkraise.Models.Polygons;

/// <summary>How the fingers of a figure close to the palm.</summary>
[Experimental("DRMODEL001")]
internal static class FingerCurl
{
    // How far each joint of a closed hand is bent, in degrees.
    private static readonly double[] s_curl = [70, 90, 60];
    private const double Thumb = 30;

    /// <summary>About which axis each joint of the fingers bends to the palm, and how far in a closed hand.</summary>
    public static Dictionary<int, (Double3 Axis, double Degrees)> Of(PolygonSkin skin, FigureBones bones)
    {
        var curls = new Dictionary<int, (Double3 Axis, double Degrees)>();
        foreach (string side in FigureBones.Sides)
            Add(curls, skin, bones, side);
        return curls;
    }

    /// <summary>Closes the hands of which a clip moves no finger; one of which it moves any is left as it is.</summary>
    /// <param name="skin">The bones of the mesh.</param>
    /// <param name="bones">What they are.</param>
    /// <param name="clip">The clip.</param>
    /// <param name="grip">How far, 0 to 1.</param>
    /// <param name="notes">Takes the hands that have no fingers to close.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public static PolygonClip Close(
        PolygonSkin skin,
        FigureBones bones,
        PolygonClip clip,
        double grip,
        List<string>? notes,
        CancellationToken cancellationToken
    )
    {
        Dictionary<int, (Double3 Axis, double Degrees)> curls = Of(skin, bones);
        if (Without(bones, curls, FigureBones.Sides) is { Length: > 0 } without)
            notes?.Add($"the clip closes no hand where the mesh has no bones for it: {string.Join(", ", without)}");
        foreach (string side in FigureBones.Sides)
        {
            int[] fingers =
            [
                .. FigureBones
                    .Fingers.SelectMany(finger =>
                        Enumerable.Range(1, 3).Select(joint => bones[$"{side}{FigureBones.Hand}{finger}{joint}"])
                    )
                    .Where(bone => bone >= 0),
            ];
            if (clip.Motions.Any(motion => fingers.Contains(motion.Bone)))
            {
                foreach (int bone in fingers)
                    curls.Remove(bone);
            }
        }

        if (curls.Count == 0)
            return clip;
        DoubleTurn[] own = skin.Turns();
        var frames = new ClipFrames(skin, clip);
        int[] order = [.. PolygonSkin.ParentsFirst(skin.Bones).Where(curls.ContainsKey)];
        var turns = order.ToDictionary(bone => bone, _ => new Quaternion[clip.Frames]);
        var places = order.ToDictionary(bone => bone, _ => new Vector3[clip.Frames]);
        var one = new Double3(1, 1, 1);
        for (int frame = 0; frame < clip.Frames; frame++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            frames.Take(frame);
            foreach (int bone in order)
            {
                // Turned from its rest as the bone it hangs on is, and then bent.
                int parent = skin.Bones[bone].Parent;
                (Double3 place, DoubleTurn rest) = skin.OnParent(bone, own);
                (Double3 axis, double degrees) = curls[bone];
                DoubleTurn bent = own[parent].Back * DoubleTurn.About(axis, degrees * grip) * own[parent] * rest;
                frames.Put(bone, place, bent, one);
                Quaternion turn = Quaternion.Normalize(frames.Turns[bone].ToSingle());
                turns[bone][frame] =
                    frame > 0 && Quaternion.Dot(turns[bone][frame - 1], turn) < 0 ? Quaternion.Negate(turn) : turn;
                places[bone][frame] = frames.Places[bone].ToSingle();
            }
        }

        return clip with
        {
            Motions =
            [
                .. clip
                    .Motions.Concat(order.Select(bone => new PolygonMotion(bone, turns[bone], places[bone])))
                    .OrderBy(motion => motion.Bone),
            ],
        };
    }

    /// <summary>Of some sides those whose hand cannot be closed, each as notes tell it.</summary>
    public static string[] Without(
        FigureBones bones,
        Dictionary<int, (Double3 Axis, double Degrees)> curls,
        IEnumerable<string> sides
    ) =>
        [
            .. sides
                .Where(side =>
                    !bones.Roles.Any(role =>
                        role.StartsWith(side + FigureBones.Hand, StringComparison.Ordinal) && curls.ContainsKey(bones[role])
                    )
                )
                .Select(side => $"the grip of {side}{FigureBones.Hand}, which has no fingers that show its palm"),
        ];

    private static void Add(
        Dictionary<int, (Double3 Axis, double Degrees)> curls,
        PolygonSkin skin,
        FigureBones bones,
        string side
    )
    {
        Double3 Rest(int bone) => new(skin.Bones[bone].Place);

        int hand = bones[side + FigureBones.Hand];
        // From the little finger to the first, which is where the thumb is, with palm and fingers a corner of a box.
        int[] knuckles =
        [
            .. FigureBones.Fingers.Skip(1).Select(finger => bones[$"{side}{FigureBones.Hand}{finger}1"]).Where(bone => bone >= 0),
        ];
        int thumb = bones[$"{side}{FigureBones.Hand}{FigureBones.Fingers[0]}1"];
        if (knuckles.Length == 0)
            return;
        Double3 ahead = knuckles.Aggregate(default(Double3), (sum, bone) => sum + Rest(bone) - Rest(hand)).Unit();
        Double3 across =
            knuckles.Length > 1 ? Rest(knuckles[0]) - Rest(knuckles[^1])
            : thumb >= 0 ? Rest(thumb) - Rest(knuckles[0])
            : default;
        Double3 palm = Double3.Cross(ahead, across).Unit() * (side == "Left" ? 1 : -1);
        if (palm == default)
            return;
        foreach (string finger in FigureBones.Fingers)
        {
            bool isThumb = finger == FigureBones.Fingers[0];
            Double3 line = default;
            for (int joint = 1; joint <= 3; joint++)
            {
                int bone = bones[$"{side}{FigureBones.Hand}{finger}{joint}"];
                if (bone < 0)
                    continue;
                int next = joint < 3 ? bones[$"{side}{FigureBones.Hand}{finger}{joint + 1}"] : -1;
                if (next >= 0)
                    line = Rest(next) - Rest(bone);
                Double3 axis = Double3.Cross(line == default ? ahead : line, palm).Unit();
                if (axis != default)
                    curls[bone] = (axis, isThumb ? Thumb : s_curl[joint - 1]);
            }
        }
    }
}
