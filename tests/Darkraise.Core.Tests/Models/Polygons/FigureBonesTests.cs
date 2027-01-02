using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>Which bone is which, by the names of the usual skeletons.</summary>
public sealed class FigureBonesTests
{
    private const string Mixamo =
        "Hips Spine<Hips Spine1<Spine Spine2<Spine1 Neck<Spine2 Head<Neck HeadTop_End<Head headfront<Head "
        + "LeftShoulder<Spine2 LeftArm<LeftShoulder LeftForeArm<LeftArm LeftHand<LeftForeArm LeftHandIndex1<LeftHand LeftHandIndex2<LeftHandIndex1 "
        + "RightShoulder<Spine2 RightArm<RightShoulder RightForeArm<RightArm RightHand<RightForeArm "
        + "LeftUpLeg<Hips LeftLeg<LeftUpLeg LeftFoot<LeftLeg LeftToeBase<LeftFoot LeftToe_End<LeftToeBase "
        + "RightUpLeg<Hips RightLeg<RightUpLeg RightFoot<RightLeg RightToeBase<RightFoot";

    [Theory]
    [InlineData(Mixamo, "Spine Spine1 Spine2")]
    // From the top down, as one service names them.
    [InlineData(
        "Hips Spine02<Hips Spine01<Spine02 Spine<Spine01 neck<Spine Head<neck head_end<Head "
            + "LeftShoulder<Spine LeftArm<LeftShoulder LeftForeArm<LeftArm LeftHand<LeftForeArm RightShoulder<Spine RightArm<RightShoulder RightForeArm<RightArm RightHand<RightForeArm "
            + "LeftUpLeg<Hips LeftLeg<LeftUpLeg LeftFoot<LeftLeg LeftToeBase<LeftFoot RightUpLeg<Hips RightLeg<RightUpLeg RightFoot<RightLeg RightToeBase<RightFoot",
        "Spine02 Spine01 Spine"
    )]
    // Unity's, with bones between thigh and shin.
    [InlineData(
        "Hips Spine<Hips Chest<Spine UpperChest<Chest Neck<UpperChest Head<Neck "
            + "LeftShoulder<UpperChest LeftUpperArm<LeftShoulder LeftLowerArm<LeftUpperArm LeftHand<LeftLowerArm RightShoulder<UpperChest RightUpperArm<RightShoulder RightLowerArm<RightUpperArm RightHand<RightLowerArm "
            + "LeftUpperLeg<Hips Bone_006<LeftUpperLeg LeftLowerLeg<Bone_006 LeftFoot<LeftLowerLeg LeftToes<LeftFoot RightUpperLeg<Hips RightLowerLeg<RightUpperLeg RightFoot<RightLowerLeg RightToes<RightFoot",
        "Spine Chest UpperChest"
    )]
    // Unreal's, below a root.
    [InlineData(
        "root pelvis<root spine_01<pelvis spine_02<spine_01 spine_03<spine_02 neck_01<spine_03 Head<neck_01 "
            + "clavicle_l<spine_03 upperarm_l<clavicle_l lowerarm_l<upperarm_l hand_l<lowerarm_l index_01_l<hand_l index_02_l<index_01_l index_04_leaf_l<index_02_l clavicle_r<spine_03 upperarm_r<clavicle_r lowerarm_r<upperarm_r hand_r<lowerarm_r "
            + "thigh_l<pelvis calf_l<thigh_l foot_l<calf_l ball_l<foot_l ball_leaf_l<ball_l thigh_r<pelvis calf_r<thigh_r foot_r<calf_r ball_r<foot_r",
        "spine_01 spine_02 spine_03"
    )]
    // A figure of dlender build.
    [InlineData(
        "hips spine<hips chest<spine neck<chest head<neck shoulder.L<chest upper.L<shoulder.L lower.L<upper.L hand.L<lower.L shoulder.R<chest upper.R<shoulder.R lower.R<upper.R hand.R<lower.R "
            + "thigh.L<hips shin.L<thigh.L foot.L<shin.L thigh.R<hips shin.R<thigh.R foot.R<shin.R skirt.0<hips",
        "spine chest"
    )]
    // The Biped of 3ds Max, once with the numbers an exporter puts behind.
    [InlineData(
        "Bip001 Bip001~Pelvis<Bip001 Bip001~Spine<Bip001~Pelvis Bip001~Spine1__12<Bip001~Spine Bip001~Neck__17<Bip001~Spine1__12 Bip001~Head__18<Bip001~Neck__17 "
            + "Bip001~L~Clavicle<Bip001~Spine1__12 Bip001~L~UpperArm<Bip001~L~Clavicle Bip001~L~Forearm<Bip001~L~UpperArm Bip001~L~Hand<Bip001~L~Forearm Bip001~R~Clavicle<Bip001~Spine1__12 Bip001~R~UpperArm<Bip001~R~Clavicle Bip001~R~Forearm<Bip001~R~UpperArm Bip001~R~Hand<Bip001~R~Forearm "
            + "Bip001~L~Thigh<Bip001~Pelvis Bip001~L~Calf<Bip001~L~Thigh Bip001~L~Foot<Bip001~L~Calf Bip001~L~Toe0<Bip001~L~Foot Bip001~R~Thigh<Bip001~Pelvis Bip001~R~Calf<Bip001~R~Thigh Bip001~R~Foot<Bip001~R~Calf Bip001~R~Toe0<Bip001~R~Foot",
        "Bip001~Spine Bip001~Spine1__12"
    )]
    public void TheUsualSkeletons_AreKnown(string bones, string spine)
    {
        PolygonSkin skin = Skin(bones);

        var found = FigureBones.Of(skin, "the mesh");

        Assert.Equal(spine.Split(' ').Select(name => name.Replace('~', ' ')), found.Spine.Select(bone => skin.Bones[bone].Name));
        foreach (string side in FigureBones.Sides)
        {
            foreach (
                string part in (string[])
                    [
                        FigureBones.Shoulder,
                        FigureBones.Arm,
                        FigureBones.ForeArm,
                        FigureBones.Hand,
                        FigureBones.UpLeg,
                        FigureBones.Leg,
                        FigureBones.Foot,
                    ]
            )
                Assert.True(found[side + part] >= 0, side + part);
        }

        // On each side its own, and nothing is two things.
        Assert.Equal(found.Roles.Count, found.Roles.Select(role => found[role]).Distinct().Count());
        Assert.All(
            found.Roles.Where(role => role.StartsWith("Left", StringComparison.Ordinal)),
            role => Assert.DoesNotContain("right", skin.Bones[found[role]].Name.ToLowerInvariant())
        );
    }

    [Theory]
    [InlineData("mixamorig:LeftUpLeg", "LeftUpLeg")]
    [InlineData("LeftHandThumb3", "LeftHandThumb3")]
    [InlineData("pinky_02_r", "RightHandPinky2")]
    [InlineData("Left Little Distal", "LeftHandPinky3")]
    [InlineData("neck_01", "Neck")]
    [InlineData("ball_r", "RightToeBase")]
    [InlineData("Bip001 L Finger0", "LeftHandThumb1")]
    [InlineData("Bip001 R Finger12__47", "RightHandIndex3")]
    [InlineData("Bip001 L Finger4", "LeftHandPinky1")]
    [InlineData("Bip001 R Toe0", "RightToeBase")]
    [InlineData("Bip001 necklace_01__50", null)]
    [InlineData("Bip001", null)]
    [InlineData("LeftToe_End", null)]
    [InlineData("index_04_leaf_l", null)]
    [InlineData("LeftHandSocket", null)]
    [InlineData("headfront", null)]
    [InlineData("head_end", null)]
    [InlineData("Bone_046", null)]
    [InlineData("LeftHandIndex4", null)]
    [InlineData("L", null)]
    [InlineData("", null)]
    public void AName_TellsItsRole(string name, string? role) => Assert.Equal(role, FigureBones.RoleOf(name));

    [Theory]
    [InlineData("index.00.L index.01.L index.02.L", "index.00.L index.01.L index.02.L")]
    [InlineData("index.00.L index.01.L index.02.L index.03.L", "index.01.L index.02.L index.03.L")]
    [InlineData("index.00.L index.01.L", "index.00.L index.01.L")]
    public void Fingers_AreCountedFromNoneToo(string bones, string joints)
    {
        string[] names = bones.Split(' ');
        string chain = string.Concat(names.Select((name, i) => $" {name}<{(i == 0 ? "LeftHand" : names[i - 1])}"));

        PolygonSkin skin = Skin(Mixamo.Replace("LeftHandIndex1<LeftHand LeftHandIndex2<LeftHandIndex1 ", "") + chain);
        var found = FigureBones.Of(skin, "the mesh");

        Assert.Equal(
            joints.Split(' '),
            Enumerable
                .Range(1, 3)
                .Select(i => found[$"LeftHandIndex{i}"])
                .Where(bone => bone >= 0)
                .Select(bone => skin.Bones[bone].Name)
        );
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void ASpine_HasAsManyBonesAsThereAre(int count)
    {
        string chain = string.Concat(Enumerable.Range(1, count).Select(i => $" back{i}<{(i == 1 ? "Hips" : $"back{i - 1}")}"));
        string bones = "Hips" + chain + $" Neck<back{count} Head<Neck " + Limbs($"back{count}");

        PolygonSkin skin = Skin(bones);

        Assert.Equal(count, FigureBones.Of(skin, "the mesh").Spine.Count);
    }

    [Fact]
    public void WhatTheFileSays_GoesBeforeTheNames()
    {
        PolygonSkin skin = Skin(Mixamo + " LeftPalm<LeftForeArm");
        int palm = skin.Bones.Count - 1;

        var found = FigureBones.Of(skin, "the mesh", new Dictionary<string, int> { ["LeftHand"] = palm });

        Assert.Equal(palm, found["LeftHand"]);
    }

    [Fact]
    public void AMissingLimb_IsRefusedByName_AndAMissingToeTold()
    {
        string bones = Mixamo
            .Replace("LeftForeArm", "ulna", StringComparison.Ordinal)
            .Replace("RightLeg", "knee", StringComparison.Ordinal);

        string said = Refused(bones);

        Assert.Contains("no bone of the clip is known as LeftForeArm, RightLeg;", said);
        var notes = new List<string>();
        FigureBones.Of(
            Skin(
                Mixamo
                    .Replace("ToeBase", "tip", StringComparison.Ordinal)
                    .Replace("LeftHandIndex2", "tip", StringComparison.Ordinal)
            ),
            "the mesh",
            null,
            notes
        );
        string note = Assert.Single(notes);
        Assert.Contains("LeftToeBase, RightToeBase, ", note);
        Assert.Contains("a finger of the right hand", note);
        Assert.Contains("LeftHandIndex2", note);
        Assert.DoesNotContain("LeftHandIndex1", note);
    }

    [Fact]
    public void TwoBonesForOneRole_AreRefused_WithBothNames()
    {
        string said = Refused(Mixamo + " calf_l<LeftUpLeg");

        Assert.Contains("two bones that could be LeftLeg, 'LeftLeg' and 'calf_l'", said);
    }

    [Fact]
    public void ALimbThatDoesNotHangTogether_IsRefused() =>
        Assert.Contains(
            "'LeftLeg' of the clip, its LeftLeg, does not hang on 'LeftUpLeg'",
            Refused(Mixamo.Replace("LeftLeg<LeftUpLeg", "LeftLeg<Hips", StringComparison.Ordinal))
        );

    private static string Refused(string bones) =>
        Assert.Throws<MalformedFileException>(() => FigureBones.Of(Skin(bones), "the clip")).Message;

    private static string Limbs(string chest) =>
        string.Join(
            ' ',
            FigureBones.Sides.Select(side =>
                $"{side}Arm<{chest} {side}ForeArm<{side}Arm {side}Hand<{side}ForeArm {side}UpLeg<Hips {side}Leg<{side}UpLeg {side}Foot<{side}Leg"
            )
        );

    private static PolygonSkin Skin(string bones)
    {
        string[][] given = [.. bones.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(one => one.Split('<'))];
        string[] names = [.. given.Select(one => one[0])];
        // A ~ is a space in a name.
        return new PolygonSkin
        {
            Bones =
            [
                .. given.Select(one => new PolygonBone(
                    one[0].Replace('~', ' '),
                    one.Length > 1 ? Array.IndexOf(names, one[1]) : -1,
                    Vector3.Zero,
                    Quaternion.Identity
                )),
            ],
            Weights = default,
        };
    }
}
