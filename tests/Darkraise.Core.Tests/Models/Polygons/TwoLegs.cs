using System.Numerics;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>
/// A made-up skeleton of a two-legged figure, in metres with Z up, whose bones' own axes point anywhere; it looks along -Y unless it
/// is turned.
/// </summary>
/// <param name="Tall">How large it is.</param>
/// <param name="Spine">How many bones the spine has.</param>
/// <param name="ArmsDown">By how many degrees its arms hang from level.</param>
/// <param name="Faces">By how many degrees it is turned about Z.</param>
/// <param name="Lean">How far its neck stands before its hips.</param>
/// <param name="HasFingers">Whether each hand has a middle finger.</param>
/// <param name="HasTwist">Whether a bone lies between thigh and shin.</param>
/// <param name="Unreal">Whether the bones have the names of Unreal's.</param>
internal sealed record TwoLegs(
    double Tall = 1,
    int Spine = 3,
    double ArmsDown = 0,
    double Faces = 0,
    double Lean = 0,
    bool HasFingers = true,
    bool HasTwist = false,
    bool Unreal = false
)
{
    private static readonly Dictionary<string, string> s_unreal = new()
    {
        ["Hips"] = "pelvis",
        ["Neck"] = "neck_01",
        ["Head"] = "Head",
        ["Shoulder"] = "clavicle",
        ["Arm"] = "upperarm",
        ["ForeArm"] = "lowerarm",
        ["Hand"] = "hand",
        ["HandMiddle1"] = "middle_01",
        ["HandMiddle2"] = "middle_02",
        ["HandMiddle3"] = "middle_03",
        ["UpLeg"] = "thigh",
        ["Leg"] = "calf",
        ["Foot"] = "foot",
        ["ToeBase"] = "ball",
    };

    /// <summary>Its bones.</summary>
    public PolygonSkin Skin()
    {
        var bones = new List<PolygonBone>();
        DoubleTurn facing = DoubleTurn.About('z', Faces);
        Add("Hips", null, new(0, 0, 1));
        string last = "Hips";
        for (int i = 1; i <= Spine; i++)
        {
            Add($"Spine{i}", last, new(0, -Lean * i / (Spine + 1), 1.05 + (0.35 * i / Spine)));
            last = $"Spine{i}";
        }

        Add("Neck", last, new(0, -Lean, 1.5));
        Add("Head", "Neck", new(0, -Lean - 0.02, 1.6));
        foreach ((string side, int sign) in ((string, int)[])[("Left", 1), ("Right", -1)])
        {
            (double sin, double cos) = Math.SinCos(double.DegreesToRadians(ArmsDown));
            var arm = new Double3(sign * 0.18, -Lean, 1.42);
            var along = new Double3(sign * cos, 0, -sin);
            Add(side + "Shoulder", last, new(sign * 0.05, -Lean, 1.42));
            Add(side + "Arm", side + "Shoulder", arm);
            Add(side + "ForeArm", side + "Arm", arm + (along * 0.27));
            Add(side + "Hand", side + "ForeArm", arm + (along * 0.52));
            for (int i = 1; HasFingers && i <= 3; i++)
                Add(
                    $"{side}HandMiddle{i}",
                    i == 1 ? side + "Hand" : $"{side}HandMiddle{i - 1}",
                    arm + (along * (0.57 + (0.04 * i)))
                );
            Add(side + "UpLeg", "Hips", new(sign * 0.1, 0, 0.95));
            if (HasTwist)
                Add(side + "UpLegTwist", side + "UpLeg", new(sign * 0.1, 0.01, 0.7));
            Add(side + "Leg", HasTwist ? side + "UpLegTwist" : side + "UpLeg", new(sign * 0.1, 0, 0.5));
            Add(side + "Foot", side + "Leg", new(sign * 0.1, 0.02, 0.08));
            Add(side + "ToeBase", side + "Foot", new(sign * 0.1, -0.12, 0.02));
        }

        return new PolygonSkin { Bones = bones, Weights = default };

        void Add(string role, string? parent, Double3 place)
        {
            // Every bone turned otherwise, and otherwise from figure to figure.
            double odd = (bones.Count * 47) + (Tall * 100) + ArmsDown;
            DoubleTurn turn = facing * DoubleTurn.About('x', odd) * DoubleTurn.About('z', 2 * odd);
            int on = parent is null ? -1 : bones.FindIndex(bone => bone.Name == Named(parent));
            bones.Add(
                new PolygonBone(Named(role), on, facing.Turned(place * Tall).ToSingle(), Quaternion.Normalize(turn.ToSingle()))
            );
        }
    }

    /// <summary>What a role is called here; the spine from below.</summary>
    public string Named(string role)
    {
        if (!Unreal)
            return role;
        if (role.StartsWith("Spine", StringComparison.Ordinal))
            return $"spine_0{role[5..]}";
        string side =
            role.StartsWith("Left", StringComparison.Ordinal) ? "Left"
            : role.StartsWith("Right", StringComparison.Ordinal) ? "Right"
            : "";
        return s_unreal.TryGetValue(role[side.Length..], out string? name)
            ? side.Length == 0
                ? name
                : $"{name}_{char.ToLowerInvariant(side[0])}"
            : role;
    }

    /// <summary>A clip in which each named bone is turned from its rest, the others going along with what they hang on.</summary>
    /// <param name="frames">How many frames.</param>
    /// <param name="turn">For a role and a frame what turns it, as the figure looks along -Y, or null.</param>
    /// <param name="way">For a frame how far the hips are from their rest, as the figure looks along -Y.</param>
    public ClipSource Clip(int frames, Func<string, int, DoubleTurn?> turn, Func<int, Double3>? way = null)
    {
        PolygonSkin skin = Skin();
        DoubleTurn facing = DoubleTurn.About('z', Faces);
        DoubleTurn[] rest = skin.Turns();
        string[] roles = [.. (this with { Unreal = false }).Skin().Bones.Select(bone => bone.Name)];
        var turns = roles.Select(_ => new Quaternion[frames]).ToArray();
        var places = roles.Select(_ => new Vector3[frames]).ToArray();
        for (int frame = 0; frame < frames; frame++)
        {
            var here = new (Double3 Place, DoubleTurn Turn)[roles.Length];
            foreach (int bone in PolygonSkin.ParentsFirst(skin.Bones))
            {
                (Double3 place, DoubleTurn own) = skin.OnParent(bone, rest);
                int parent = skin.Bones[bone].Parent;
                here[bone] =
                    parent < 0
                        ? (place + facing.Turned(way?.Invoke(frame) ?? default), own)
                        : (here[parent].Place + here[parent].Turn.Turned(place), here[parent].Turn * own);
                if (turn(roles[bone], frame) is DoubleTurn from)
                    here[bone].Turn = facing * from * facing.Back * rest[bone];
                (turns[bone][frame], places[bone][frame]) = (
                    Quaternion.Normalize(here[bone].Turn.ToSingle()),
                    here[bone].Place.ToSingle()
                );
            }
        }

        return new ClipSource(
            "made up",
            skin,
            new PolygonClip(
                "made",
                30,
                frames,
                [.. roles.Select((_, bone) => new PolygonMotion(bone, turns[bone], places[bone]))]
            )
        )
        {
            IsRestKnown = true,
        };
    }
}
