using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Comparing;

public sealed class ModelPiecesTests
{
    [Fact]
    public void TakeApart_AModelOfOneMesh_GivesANodeForEveryPieceWhereItStands()
    {
        MadeFigure figure = new MadeFigure()
            .Box("body", -20, 20, -10, 10, 60, 200)
            .Coloured(200, 0, 0)
            .Oval("head", 0, 0, 40, 20, 20, 30)
            .Coloured(0, 200, 0);

        Model model = ModelPieces.TakeApart(figure.BuildAsOne());

        // The box has points of its own for every side, and hangs together all the same. The oval has more triangles.
        IReadOnlyList<ModelPart> parts = ModelParts.Of(model);
        Assert.Equal(["figure#1", "figure#2"], parts.Select(part => part.Name));
        Assert.Equal(12, parts[1].Triangles);
        Assert.Equal([1, 0], parts.Select(part => MeshOf(model, part).Primitives[0].Material));
        Assert.Equal(24, MeshOf(model, parts[1]).Primitives[0].Positions.Length);
        Assert.Equal(ModelFacts.Of(figure.Build()).Bounds, ModelFacts.Of(model).Bounds);
    }

    [Fact]
    public void TakeApart_AModelOfWholeParts_IsTheSameModel()
    {
        Model model = new MadeFigure().Box("body", -20, 20, -10, 10, 60, 200).Box("head", -10, 10, -10, 10, 20, 50).Build();

        Assert.Same(model, ModelPieces.TakeApart(model));
    }

    [Fact]
    public void TakeApart_KeepsSkinAndWhatMovesTheMorphs()
    {
        MadeFigure figure = new MadeFigure().Box("a", -20, -10, -10, 10, 60, 200).Box("b", 10, 20, -10, 10, 60, 200);
        MeshPrimitive[] primitives =
        [
            .. figure
                .BuildAsOne()
                .Meshes[0]
                .Primitives.Select(
                    (primitive, p) =>
                        new MeshPrimitive
                        {
                            Positions = primitive.Positions,
                            Indices = primitive.Indices,
                            Influences = Enumerable
                                .Repeat(new JointInfluences((ushort)p, 0, 0, 0, Vector4.UnitX), primitive.Positions.Length)
                                .ToArray(),
                            Targets = [new MorphTarget { PositionDeltas = new Vector3[primitive.Positions.Length] }],
                        }
                ),
        ];
        var channel = new AnimationChannel
        {
            Node = 0,
            Path = AnimationPath.Weights,
            Times = new float[] { 0 },
            Values = new float[] { 1 },
        };
        var model = new Model
        {
            Nodes = [new ModelNode { Mesh = 0, Skin = 0 }],
            SceneRoots = [0],
            Meshes =
            [
                new ModelMesh
                {
                    Name = "coat",
                    Primitives = primitives,
                    Weights = [0.5f],
                },
            ],
            Skins = [new ModelSkin { Joints = [0] }],
            Animations = [new ModelAnimation { Channels = [channel] }],
        };

        Model apart = ModelPieces.TakeApart(model);

        Assert.Equal(["coat#1", "coat#2"], ModelParts.Of(apart).Select(part => part.Name));
        Assert.Equal([1, 2], apart.Animations[0].Channels.Select(moved => moved.Node));
        for (int p = 0; p < 2; p++)
        {
            Assert.Equal(0, apart.Nodes[p + 1].Skin);
            ModelMesh mesh = apart.Meshes[apart.Nodes[p + 1].Mesh!.Value];
            Assert.Equal((1, 0.5f), (mesh.TargetCount, mesh.Weights[0]));
            Assert.Equal((ushort)p, mesh.Primitives[0].Influences.Span[0].Joint0);
        }
    }

    [Fact]
    public void TakeApart_AHeapOfLooseTriangles_StaysWithinItsMost()
    {
        const int Loose = 1_500;
        Vector3[] positions =
        [
            .. Enumerable.Range(0, Loose * 3).Select(i => new Vector3(i / 3, i % 3 == 1 ? 1 : 0, i % 3 == 2 ? 1 : 0)),
        ];
        Model heap = new MadeFigure().Raw("heap", positions, [.. Enumerable.Range(0, Loose * 3).Select(i => (uint)i)]).Build();

        IReadOnlyList<ModelPart> parts = ModelParts.Of(ModelPieces.TakeApart(heap));

        Assert.Equal((ModelPieces.Most, Loose), (parts.Count, parts.Sum(part => part.Triangles)));
        Assert.Equal(Loose - ModelPieces.Most + 1, parts[^1].Triangles);
    }

    private static ModelMesh MeshOf(Model model, ModelPart part) => model.Meshes[model.Nodes[part.Node].Mesh!.Value];
}
