using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Gltf;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>A model whose file shows it in the middle of a movement, opened as its skin was bound.</summary>
public sealed class BoundPoseTests
{
    private static readonly PolygonModelOptions s_bound = new() { Bound = true };

    [Fact]
    public void AModelSavedInAPose_IsOpenedAsItsSkinWasBound()
    {
        Model rest = Figure();
        Model saved = Saved(rest);
        PolygonMesh wanted = PolygonModel.Open(rest);

        PolygonMesh shown = PolygonModel.Open(saved);
        PolygonMesh bound = PolygonModel.Open(saved, options: s_bound);

        // As the file shows it, the hand is somewhere else, and its skin with it.
        Assert.True(Apart(wanted, shown, "LeftHand") > 0.1f);
        Assert.True(wanted.Points.ToArray().Zip(shown.Points.ToArray(), Vector3.Distance).Max() > 0.1f);
        Assert.All(wanted.Skin!.Bones, bone => Assert.InRange(Apart(wanted, bound, bone.Name), 0, 1e-4f));
        Assert.All(
            wanted.Skin.Bones.Zip(bound.Skin!.Bones),
            two => Assert.InRange(MathF.Abs(Quaternion.Dot(two.First.Turn, two.Second.Turn)), 0.99999f, 1.00001f)
        );
        Assert.InRange(wanted.Points.ToArray().Zip(bound.Points.ToArray(), Vector3.Distance).Max(), 0, 1e-4f);
    }

    [Fact]
    public void ABoneThatNoSkinKnows_GoesWithTheOneItHangsOn()
    {
        Model saved = Saved(WithEnd(Figure()));

        PolygonMesh bound = PolygonModel.Open(saved, options: s_bound);

        PolygonMesh wanted = PolygonModel.Open(WithEnd(Figure()));
        Assert.InRange(Apart(wanted, bound, "End"), 0, 1e-4f);
    }

    [Fact]
    public void AModelThatStandsAsItWasBound_IsTheSameBitForBit()
    {
        Model rest = Figure();

        Assert.Equal(PolygonModel.Open(rest).Points.ToArray(), PolygonModel.Open(rest, options: s_bound).Points.ToArray());
        Assert.Equal(PolygonModel.Open(rest).Skin!.Bones, PolygonModel.Open(rest, options: s_bound).Skin!.Bones);
    }

    [Fact]
    public void ASkinThatDoesNotSayHowItWasBound_LeavesTheBonesWhereTheyAre()
    {
        Model saved = Saved(Figure());
        ModelSkin skin = saved.Skins[0];
        Model silent = Of(
            saved,
            saved.Nodes,
            [new ModelSkin { Joints = skin.Joints, InverseBindMatrices = [.. skin.Joints.Select(_ => Matrix4x4.Identity)] }]
        );

        Assert.Equal(PolygonModel.Open(silent).Skin!.Bones, PolygonModel.Open(silent, options: s_bound).Skin!.Bones);
    }

    [Fact]
    public void AClipOfAFileSavedInAPose_IsMovedAsFromTheRest()
    {
        Model rest = Figure();
        PolygonSkin target = new TwoLegs(ArmsDown: 55).Skin();

        PolygonClip wanted = Move(target, ClipSource.Open(rest));
        PolygonClip moved = Move(target, ClipSource.Open(Saved(rest)));

        Assert.Equal(wanted.Motions.Count, moved.Motions.Count);
        Assert.All(
            wanted.Motions.Zip(moved.Motions),
            two =>
                Assert.All(
                    two.First.Turns.ToArray().Zip(two.Second.Turns.ToArray()),
                    turn => Assert.InRange(MathF.Abs(Quaternion.Dot(turn.First, turn.Second)), 0.99999f, 1.00001f)
                )
        );
    }

    [Fact]
    public void AFileAsksForIt()
    {
        string folder = Directory.CreateTempSubdirectory("bound-pose").FullName;
        try
        {
            using (FileStream glb = File.Create(Path.Combine(folder, "saved.glb")))
                GlbWriter.Write(Saved(Figure()), glb);
            string path = Path.Combine(folder, "file.json");
            File.WriteAllText(path, """{ "version": 1, "model": "saved.glb", "bound": true }""");

            Assert.InRange(Apart(PolygonModel.Open(Figure()), PolygonMeshFile.Read(path).Mesh, "LeftHand"), 0, 1e-4f);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static PolygonClip Move(PolygonSkin skin, ClipSource source) =>
        new ClipStep(source, "moved", ClipWay.Moved).Run(TwoLegs.Mesh(skin)).Clips[0];

    private static float Apart(PolygonMesh one, PolygonMesh other, string bone) =>
        Vector3.Distance(one.Skin!.Bones[one.Skin.Number(bone)].Place, other.Skin!.Bones[other.Skin.Number(bone)].Place);

    /// <summary>A figure that swings its left arm.</summary>
    private static Model Figure()
    {
        var legs = new TwoLegs();
        PolygonSkin skin = legs.Skin();
        PolygonClip clip = legs.Clip(8, (role, frame) => role == "LeftArm" ? DoubleTurn.About('x', 8 * frame) : null).Clip;
        return TwoLegs.Body(skin).With(clips: [clip]).ToModel();
    }

    /// <summary>The same with an arm and a thigh turned in its nodes alone, as a file has it that was saved in a pose.</summary>
    private static Model Saved(Model model) =>
        Of(
            model,
            [
                .. model.Nodes.Select(node =>
                {
                    if (node.Name is not ("LeftArm" or "RightUpLeg"))
                        return node;
                    var turn = Quaternion.CreateFromYawPitchRoll(0.4f, 0.7f, -0.5f);
                    NodeTransform rest = node.Rest!.Value;
                    rest = rest with { Rotation = Quaternion.Normalize(rest.Rotation * turn) };
                    return Node(node, rest.ToMatrix(), rest, node.Children);
                }),
            ],
            model.Skins
        );

    /// <summary>With a bone behind the left hand that the skin does not name.</summary>
    private static Model WithEnd(Model model)
    {
        int hand = model.Nodes.Select(node => node.Name).ToList().IndexOf("LeftHand");
        var rest = new NodeTransform(new Vector3(0, 0.1f, 0), Quaternion.Identity, Vector3.One);
        return Of(
            model,
            [
                .. model.Nodes.Select(
                    (node, i) =>
                        i == hand ? Node(node, node.LocalTransform, node.Rest, [.. node.Children, model.Nodes.Count]) : node
                ),
                new ModelNode
                {
                    Name = "End",
                    Parent = hand,
                    LocalTransform = rest.ToMatrix(),
                    Rest = rest,
                },
            ],
            model.Skins
        );
    }

    private static ModelNode Node(ModelNode node, Matrix4x4 local, NodeTransform? rest, IReadOnlyList<int> children) =>
        new()
        {
            Name = node.Name,
            Parent = node.Parent,
            Children = children,
            LocalTransform = local,
            Rest = rest,
            Mesh = node.Mesh,
            Skin = node.Skin,
        };

    private static Model Of(Model model, IReadOnlyList<ModelNode> nodes, IReadOnlyList<ModelSkin> skins) =>
        new()
        {
            Nodes = nodes,
            SceneRoots = model.SceneRoots,
            Meshes = model.Meshes,
            Materials = model.Materials,
            Skins = skins,
            Animations = model.Animations,
        };
}
