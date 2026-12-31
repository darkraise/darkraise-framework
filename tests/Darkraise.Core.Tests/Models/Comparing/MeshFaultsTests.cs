using System.Numerics;
using System.Text;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Comparing;

public sealed class MeshFaultsTests
{
    [Fact]
    public void Find_ClosedParts_HaveNone()
    {
        Model model = new MadeFigure().Box("box", -10, 10, -10, 10, 100, 120).Oval("ball", 0, 0, 80, 40, 30, 40).Build();

        MeshFaults faults = MeshFaults.Find(model);

        Assert.Empty(faults.All);
        Assert.Equal((0, 0), (faults.BadEdges, faults.EmptyTriangles));
    }

    [Theory]
    [InlineData("missing", MeshFaultKind.OpenEdge)]
    [InlineData("doubled", MeshFaultKind.CrowdedEdge)]
    [InlineData("turned", MeshFaultKind.TurnedNeighbours)]
    public void Find_OneWrongTriangle_IsReportedAtItsThreeEdges(string wrong, MeshFaultKind expected)
    {
        MeshFaults faults = MeshFaults.Find(
            Box(indices =>
                wrong switch
                {
                    "missing" => indices[3..],
                    "doubled" => [.. indices, .. indices[..3]],
                    _ => [indices[0], indices[2], indices[1], .. indices[3..]],
                }
            )
        );

        Assert.Equal([expected, expected, expected], faults.All.Select(fault => fault.Kind));
        Assert.All(faults.All, fault => Assert.Equal("box", fault.Part));
        Assert.Equal((3, 0), (faults.BadEdges, faults.EmptyTriangles));
        // The first triangle lies on the figure's right side, x -10, and spans its lower back, upper back and upper front.
        Assert.Equal(
            [(-10, 0, 100), (-10, 0, 110), (-10, 10, 110)],
            faults
                .All.Select(fault => References().PlaceOf(fault.Place))
                .Select(place => ((int)Math.Round(place.X), (int)Math.Round(place.Y), (int)Math.Round(place.Row)))
                .Order()
        );
    }

    [Fact]
    public void Find_TrianglesWithoutArea_AreCountedApartFromBadEdges()
    {
        MeshFaults faults = MeshFaults.Find(Box(indices => [.. indices, 0, 0, 1]));

        Assert.Equal(MeshFaultKind.EmptyTriangle, Assert.Single(faults.All).Kind);
        Assert.Equal((0, 1), (faults.BadEdges, faults.EmptyTriangles));
    }

    [Fact]
    public void Find_ASkinnedPart_GivesThePlaceItIsDrawnAt()
    {
        Model box = Box(indices => indices[3..]);
        Model model = new()
        {
            SceneRoots = [0, 1],
            Meshes = [new ModelMesh { Primitives = [Skinned(box.Meshes[0].Primitives[0])] }],
            Nodes =
            [
                new ModelNode
                {
                    Name = "skin",
                    Mesh = 0,
                    Skin = 0,
                },
                new ModelNode { Name = "joint", LocalTransform = Matrix4x4.CreateTranslation(0, 5, 0) },
            ],
            Skins = [new ModelSkin { Joints = [1], InverseBindMatrices = [Matrix4x4.Identity] }],
        };

        Assert.All(MeshFaults.Find(model).All, fault => Assert.InRange(fault.Place.Y, 4.7f, 5.3f));
    }

    [Fact]
    public void Find_Cancelled_Stops()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => MeshFaults.Find(Box(indices => indices), stop.Token));
    }

    private static MeshPrimitive Skinned(MeshPrimitive primitive) =>
        new()
        {
            Positions = primitive.Positions,
            Indices = primitive.Indices,
            Influences = Enumerable.Repeat(new JointInfluences(0, 0, 0, 0, new Vector4(1, 0, 0, 0)), 24).ToArray(),
        };

    private static Model Box(Func<uint[], uint[]> change)
    {
        Model model = new MadeFigure().Box("box", -10, 10, -10, 10, 100, 120).Build();
        MeshPrimitive box = model.Meshes[0].Primitives[0];
        Vector3 middle = model.Nodes[1].LocalTransform.Translation;
        return new MadeFigure()
            .Raw("box", [.. box.Positions.ToArray().Select(point => point + middle)], change(box.Indices.ToArray()))
            .Build();
    }

    private static ReferenceSet References() =>
        ReferenceSet.Read(
            Encoding.UTF8.GetBytes(
                """{ "metresPerDot": 0.01, "groundRow": 200, "front": { "picture": "front", "centre": 20 } }"""
            ),
            _ => ByteSource.FromMemory(new DrawnPicture(40, 40).Box(10, 10, 30, 30).Png())
        );
}
