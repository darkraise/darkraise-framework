using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Building;

/// <summary>The doll of the format's overview: head, body, two arms and a cone skirt.</summary>
public sealed class FigureBuilderTests
{
    private static readonly BuiltFigure Doll = FigureBuilder.Build(Figures.Read(FigureFormat.Doll));

    [Fact]
    public void Doll_IsClosedAndWoundOutwards()
    {
        MeshFaults faults = MeshFaults.Find(Doll.Model);

        Assert.Empty(faults.All);
        foreach (BuiltPart part in Doll.Parts)
        {
            MeshPrimitive mesh = Doll.Mesh(part.Name);
            Assert.True(mesh.Volume() > 100, part.Name);
            AssertNormalsFollowTheTriangles(mesh);
        }
    }

    [Fact]
    public void Doll_HasOneNodeForEachPart()
    {
        Assert.Equal(["head", "body", "arm.L", "arm.R", "skirt"], Doll.Parts.Select(part => part.Name));
        Assert.Equal(Doll.Parts.Select(part => part.Name), ModelParts.Of(Doll.Model).Select(part => part.Name));
        Assert.Equal(Doll.Parts.Select(part => part.Triangles), ModelParts.Of(Doll.Model).Select(part => part.Triangles));
        Assert.Equal("doll", Doll.Model.Nodes[Doll.Model.SceneRoots[0]].Name);
    }

    [Fact]
    public void Doll_TheOtherArmIsTheMirroredOne()
    {
        Vector3[] left = Doll.Dots("arm.L");
        Vector3[] right = Doll.Dots("arm.R");

        Assert.Equal(Sorted(left.Select(p => p with { X = -p.X })), Sorted(right));
        Assert.Equal(Doll.Mesh("arm.L").Volume(), Doll.Mesh("arm.R").Volume(), 0.01);

        static IEnumerable<Vector3> Sorted(IEnumerable<Vector3> points) =>
            points.OrderBy(p => p.Z).ThenBy(p => p.X).ThenBy(p => p.Y);
    }

    [Fact]
    public void Doll_BuiltTwice_HasTheSameBytes() =>
        Assert.Equal(Doll.Glb(), FigureBuilder.Build(Figures.Read(FigureFormat.Doll)).Glb());

    [Fact]
    public void Doll_EveryPointKnowsItsPlace()
    {
        foreach (BuiltPart part in Doll.Parts)
        {
            MeshPrimitive mesh = Doll.Mesh(part.Name);
            ReadOnlyMemory<Vector2> places = Assert.Single(mesh.TexCoords);
            Assert.Equal(mesh.Positions.Length, places.Length);
            Assert.All(places.ToArray(), place => Assert.True(place is { X: >= 0 and <= 1, Y: >= 0 and <= 1 }));
        }

        // Along runs from the first row to the last, across from the front round by the figure's own left.
        Vector3[] dots = Doll.Dots("skirt");
        Vector2[] at = Doll.Mesh("skirt").TexCoords[0].ToArray();
        for (int i = 0; i < dots.Length; i++)
        {
            if (at[i].X == 0.25f && at[i].Y == 1)
                Assert.True(dots[i].X > 30 && dots[i].Z > 150, dots[i].ToString());
            if (at[i].X == 0.5f && at[i].Y == 0)
                Assert.True(dots[i].Y > 5 && dots[i].Z < 150, dots[i].ToString());
        }
    }

    [Fact]
    public void Doll_StandsWhereItsNumbersSay()
    {
        Vector3[] head = Doll.Dots("head");

        Assert.Equal(20, head.Min(p => p.Z), 0.01);
        Assert.Equal(70, head.Max(p => p.Z), 0.01);
        Assert.Equal(20, head.Max(p => p.X), 0.3);
        Assert.Equal(-20, head.Min(p => p.X), 0.3);
    }

    [Fact]
    public void OnlyOnePart_IsBuiltAlone()
    {
        FigureFile file = Figures.Read(FigureFormat.Doll);

        BuiltFigure arm = FigureBuilder.Build(file, "arm.R");

        Assert.Equal("arm.R", Assert.Single(arm.Parts).Name);
        Assert.Equal(Doll.Dots("arm.R"), arm.Dots("arm.R"));
        var error = Assert.Throws<ArgumentException>(() => FigureBuilder.Build(file, "leg"));
        Assert.Contains("leg", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AStoppedBuild_Stops()
    {
        FigureFile file = Figures.Read(FigureFormat.Doll);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            FigureBuilder.Build(file, cancellationToken: new CancellationToken(true))
        );
    }

    [Fact]
    public void ColoursAreTheMaterials()
    {
        BuiltFigure figure = FigureBuilder.Build(
            Figures.Read(
                $$"""
                { "dlender": 1, {{Figures.Views}}, "colours": { "red": "#FF0000" }, "parts": [
                  { "name": "a", "shape": "tube", "colour": "red", "path": [[0, 0, 10, 5], [0, 0, 50, 5]] },
                  { "name": "b", "shape": "tube", "colour": "#FF0000", "path": [[0, 0, 10, 5], [0, 0, 50, 5]] },
                  { "name": "c", "shape": "tube", "path": [[0, 0, 10, 5], [0, 0, 50, 5]] } ] }
                """
            )
        );

        Assert.Equal(2, figure.Model.Materials.Count);
        Assert.Equal(new Vector4(1, 0, 0, 1), figure.Model.Materials[figure.Mesh("b").Material!.Value].BaseColorFactor);
        Assert.Equal("red", figure.Model.Materials[0].Name);
    }

    private static void AssertNormalsFollowTheTriangles(MeshPrimitive mesh)
    {
        Vector3[] positions = mesh.Positions.ToArray();
        Vector3[] normals = mesh.Normals.ToArray();
        uint[] indices = mesh.Indices.ToArray();
        for (int t = 0; t < indices.Length; t += 3)
        {
            Vector3 a = positions[indices[t]];
            var face = Vector3.Normalize(Vector3.Cross(positions[indices[t + 1]] - a, positions[indices[t + 2]] - a));
            for (int corner = 0; corner < 3; corner++)
            {
                Assert.Equal(1, normals[indices[t + corner]].Length(), 0.001);
                Assert.True(Vector3.Dot(face, normals[indices[t + corner]]) > 0.3);
            }
        }
    }
}
