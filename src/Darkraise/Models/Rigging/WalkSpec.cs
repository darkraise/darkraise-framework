using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Rigging;

/// <summary>How a figure walks, read and checked: how far its limbs go in the steps that are built in.</summary>
/// <param name="Step">How large the steps are, 1 being a grown person's brisk ones.</param>
/// <param name="Arms">How far the upper arms swing to each side, in degrees.</param>
/// <param name="Down">How far they come down towards the body, in degrees.</param>
/// <param name="Elbow">How far the elbows are bent on average, in degrees.</param>
/// <param name="Knee">How far the knees stay bent when they are straightest, in degrees.</param>
[Experimental("DRMODEL001")]
internal sealed record WalkSpec(double Step, double Arms, double Down, double Elbow, double Knee)
{
    private static readonly NumberKey StepKey = new(
        "step",
        0,
        1.5,
        0.72,
        "How large the steps are: at 1 the thighs go 29 degrees to the front and 11 to the back."
    );
    private static readonly NumberKey ArmsKey = new(
        "arms",
        0,
        60,
        13,
        "How far the upper arms swing to the front and to the back, in degrees."
    );
    private static readonly NumberKey DownKey = new(
        "down",
        -45,
        90,
        4,
        "How far the arms come down towards the body from where the pictures have them, in degrees: about 4 when they hang, 40 when they are spread out."
    );
    private static readonly NumberKey ElbowKey = new("elbow", 0, 90, 9, "How far the elbows are bent, in degrees.");
    private static readonly NumberKey KneeKey = new(
        "knee",
        0,
        45,
        3,
        "How far the knees stay bent when they are straightest, in degrees."
    );

    /// <summary>The bones a walk turns; without them there is none.</summary>
    private static readonly string[] Needed = ["hips", "chest", "head", "upper.L", "lower.L", "thigh.L", "shin.L", "foot.L"];

    public static readonly FormatPage Page = new(
        "walk",
        "With it the figure walks: a clip of 32 frames, 30 a second, on the spot and without an end. It needs the bones hips, chest, head, upper.L, lower.L, thigh.L, shin.L and foot.L, each hanging on the hips in the end, and moves spine, neck, shoulder.L and hand.L too when they are there. A ring that hangs on the hips is pushed by the thighs, and what has a hang keeps hanging. In every frame the lowest point of the figure stands on the ground. {} is the usual walk; the answer says under motion what goes wrong in it, and walk.png shows eight of its moments.",
        [StepKey, ArmsKey, DownKey, ElbowKey, KneeKey],
        """
        "walk": { "step": 0.65, "arms": 16 }
        """
    );

    public static WalkSpec Read(FileNode node, RigSpec? rig)
    {
        node.Allow([.. Page.Keys.Select(key => key.Name)]);
        if (rig is null)
            throw node.Refuse("there are no bones to walk with: give the file a \"rig\" too");
        foreach (string name in Needed)
            if (rig.NumberOf(name) < 0)
                throw node.Refuse($"the rig has no bone '{name}', which a walk needs");
        int hips = rig.NumberOf("hips");
        if (rig.Bones[hips].Parent >= 0)
            throw node.Refuse("the bone 'hips' has a parent: in a walk all bones hang on the hips, and they on none");
        if (rig.Bones.FirstOrDefault(bone => bone.Parent < 0 && bone.Name != "hips") is BoneSpec loose)
            throw node.Refuse(
                $"the bone '{loose.Name}' has no parent, so it would stay behind: in a walk every bone hangs on the hips in the end"
            );

        return new WalkSpec(StepKey.Read(node), ArmsKey.Read(node), DownKey.Read(node), ElbowKey.Read(node), KneeKey.Read(node));
    }
}
