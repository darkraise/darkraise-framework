using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Polygons;

/// <summary>The names of the marks a <see cref="SkeletonStep"/> takes, the bones they stand for, and which have to be there.</summary>
[Experimental("DRMODEL001")]
internal static class JointMarks
{
    public const string Left = "Left",
        Right = "Right";

    public static readonly string[] Sides = [Left, Right];

    /// <summary>The marks of a side, each with the bone whose joint it is.</summary>
    public static readonly (string Mark, string Bone)[] Limbs =
    [
        ("Shoulder", "Arm"),
        ("Elbow", "ForeArm"),
        ("Wrist", "Hand"),
        ("Hip", "UpLeg"),
        ("Knee", "Leg"),
        ("Ankle", "Foot"),
        ("Toe", "ToeBase"),
    ];

    public static readonly string[] Fingers = ["Thumb", "Index", "Middle", "Ring", "Pinky"];

    /// <summary>The bones of a finger.</summary>
    public const int Joints = 3;

    /// <summary>The bones of the body, each after the one it hangs on.</summary>
    public static readonly (string Bone, string? Parent)[] Body =
    [
        ("Hips", null),
        ("Spine", "Hips"),
        ("Spine1", "Spine"),
        ("Spine2", "Spine1"),
        ("Neck", "Spine2"),
        ("Head", "Neck"),
        .. Sides.SelectMany(side =>
            new (string, string?)[]
            {
                (side + "Shoulder", "Spine2"),
                (side + "Arm", side + "Shoulder"),
                (side + "ForeArm", side + "Arm"),
                (side + "Hand", side + "ForeArm"),
                (side + "UpLeg", "Hips"),
                (side + "Leg", side + "UpLeg"),
                (side + "Foot", side + "Leg"),
                (side + "ToeBase", side + "Foot"),
            }
        ),
    ];

    public static readonly string[] All =
    [
        "neck",
        "head",
        .. Sides.SelectMany(side => Limbs.Select(limb => side + limb.Mark)),
        .. Sides.SelectMany(side => Fingers.SelectMany(finger => new[] { Knuckle(side, finger), Tip(side, finger) })),
    ];

    public static string Knuckle(string side, string finger) => $"{side}{finger}Knuckle";

    public static string Tip(string side, string finger) => $"{side}{finger}Tip";

    public static string Finger(string side, string finger, int joint) => $"{side}Hand{finger}{joint}";

    public static string Other(string side) => side == Left ? Right : Left;

    /// <summary>The bones that some marks lead to and what they hang on; of a finger, some may be there already.</summary>
    /// <param name="marks">The names of the marks, one at least.</param>
    /// <param name="there">The names of the bones the mesh has.</param>
    /// <exception cref="BoneException">A mark is unknown, given twice or missing, or there is no hand for a finger.</exception>
    public static (string Bone, string? Parent)[] Bones(IReadOnlyList<string> marks, IReadOnlyCollection<string> there)
    {
        var given = new HashSet<string>(StringComparer.Ordinal);
        foreach (string mark in marks)
        {
            if (!All.Contains(mark))
                throw Refuse(mark, $"there is no such mark; the nearest is '{FileNode.Nearest(mark, All)}'");
            if (!given.Add(mark))
                throw Refuse(mark, "this mark is given twice");
        }

        bool body = HasBody(given);
        // Those that were there go for the bones of a body.
        IReadOnlyCollection<string> fingers = body ? [] : there;
        var bones = new List<(string, string?)>();
        if (body)
        {
            foreach (string mark in new[] { "neck", "head" })
                Need(mark, "");
            string[] sides = [.. Sides.Where(side => HasLimbs(given, side))];
            foreach (string side in sides.Length > 0 ? sides : [Left])
            {
                foreach ((string mark, _) in Limbs)
                    Need(side + mark, "; only a whole side can be left out");
            }

            bones.AddRange(Body);
        }

        foreach (string side in Sides)
        {
            foreach (string finger in FingersOf(given, side, fingers))
            {
                if (!given.Contains(Knuckle(FingerSide(given, side), finger)))
                    throw Refuse(Tip(side, finger), $"'{Knuckle(side, finger)}' is missing beside it");
                if (!given.Contains(Tip(FingerSide(given, side), finger)))
                    throw Refuse(Knuckle(side, finger), $"'{Tip(side, finger)}' is missing beside it");
                string hand = side + "Hand";
                string named = Knuckle(FingerSide(given, side), finger);
                if (!body && !there.Contains(hand))
                    throw Refuse(named, $"there is no bone '{hand}' for it to hang on; the marks of the body make one");
                for (int joint = 1; joint <= Joints; joint++)
                {
                    string bone = Finger(side, finger, joint);
                    bones.Add((bone, joint == 1 ? hand : Finger(side, finger, joint - 1)));
                }
            }
        }

        return [.. bones];

        void Need(string mark, string but)
        {
            if (!given.Contains(mark))
                throw new BoneException("marks", $"'{mark}' is missing{but}");
        }
    }

    public static bool HasBody(IReadOnlyCollection<string> marks) =>
        marks.Contains("neck") || marks.Contains("head") || Sides.Any(side => HasLimbs(marks, side));

    /// <summary>Whether a side of the body is marked; else it is mirrored.</summary>
    public static bool HasLimbs(IReadOnlyCollection<string> marks, string side) =>
        Limbs.Any(limb => marks.Contains(side + limb.Mark));

    /// <summary>The side whose finger marks a hand takes: its own, or the other's when it has none.</summary>
    public static string FingerSide(IReadOnlyCollection<string> marks, string side) =>
        Marked(marks, side).Length > 0 ? side : Other(side);

    /// <summary>
    /// The fingers a hand gets: those marked on it, or else those of the other hand, unless it has fingers from before.
    /// </summary>
    /// <param name="marks">The names of the marks.</param>
    /// <param name="side">The hand's side.</param>
    /// <param name="there">The bones that were there and stay.</param>
    public static string[] FingersOf(IReadOnlyCollection<string> marks, string side, IReadOnlyCollection<string> there)
    {
        string from = FingerSide(marks, side);
        return from != side && Fingers.Any(finger => there.Contains(Finger(side, finger, 1))) ? [] : Marked(marks, from);
    }

    private static string[] Marked(IReadOnlyCollection<string> marks, string side) =>
        [.. Fingers.Where(finger => marks.Contains(Knuckle(side, finger)) || marks.Contains(Tip(side, finger)))];

    public static BoneException Refuse(string mark, string why) => new($"marks.{mark}", why);
}
