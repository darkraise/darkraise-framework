using System.Numerics;
using System.Text;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Painting;
using Darkraise.Tests.Models.Comparing;

namespace Darkraise.Tests.Models.Painting;

public sealed class TextureLayoutTests
{
    [Theory]
    [InlineData("box", 6)]
    [InlineData("ball", 20)]
    [InlineData("stairs", 12)]
    [InlineData("melt", 60)]
    public void Of_EveryTriangleHasAPlaceAndNoTexelTwo(string name, int mostPieces)
    {
        TextureLayout layout = TextureLayout.Of(Made(name), 512);

        Assert.InRange(layout.Pieces, 1, mostPieces);
        Assert.InRange(layout.Used, 0.3, 1);
        var hits = new int[512 * 512];
        int number = 0;
        int without = 0;
        foreach (MeshPrimitive mesh in layout.Model.Meshes.SelectMany(mesh => mesh.Primitives))
        {
            (Vector2[] places, uint[] indices) = (mesh.TexCoords[0].ToArray(), mesh.Indices.ToArray());
            Assert.All(places, place => Assert.True(place is { X: >= 0 and <= 1, Y: >= 0 and <= 1 }));
            for (int i = 0; i < indices.Length; i += 3, number++)
                without += Hit(places[indices[i]], places[indices[i + 1]], places[indices[i + 2]], number) > 0 ? 0 : 1;
        }

        Assert.Equal(1, hits.Max());
        Assert.Equal(0, without);
        Assert.Equal(layout.Used, layout.Owners.Count(owner => owner >= 0) / (512.0 * 512), 6);

        // Counts the texels whose middle is truly inside; one on an edge is nobody's here. Gives the area.
        double Hit(Vector2 a, Vector2 b, Vector2 c, int triangle)
        {
            (double X, double Y)[] at = [.. new[] { a, b, c }.Select(place => (place.X * 512.0, place.Y * 512.0))];
            double twice = Side(at[0], at[1], at[2]);
            for (int y = (int)at.Min(p => p.Y); y <= (int)at.Max(p => p.Y) && y < 512; y++)
            {
                for (int x = (int)at.Min(p => p.X); x <= (int)at.Max(p => p.X) && x < 512; x++)
                {
                    (double, double) middle = (x + 0.5, y + 0.5);
                    if (Enumerable.Range(0, 3).All(i => Side(at[i], at[(i + 1) % 3], middle) * Math.Sign(twice) > 0))
                    {
                        hits[(y * 512) + x]++;
                        Assert.Equal(triangle, layout.Owners[(y * 512) + x]);
                    }
                }
            }

            return Math.Abs(twice);
        }

        static double Side((double X, double Y) a, (double X, double Y) b, (double X, double Y) c) =>
            ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));
    }

    [Fact]
    public void Of_Detail2_GivesTwiceTheLength()
    {
        Model model = new MadeFigure().Box("a", -10, 10, -10, 10, 0, 20).Box("b", 30, 50, -10, 10, 0, 20).Build();

        TextureLayout layout = TextureLayout.Of(model, 512, new Dictionary<int, double> { [1] = 2 });

        Assert.Equal(0.2 * layout.TexelsPerMetre, LongestEdge(0) / Math.Sqrt(2), 0.1);
        Assert.Equal(0.4 * layout.TexelsPerMetre, LongestEdge(1) / Math.Sqrt(2), 0.1);

        double LongestEdge(int mesh)
        {
            MeshPrimitive primitive = layout.Model.Meshes[mesh].Primitives[0];
            (Vector2[] places, uint[] indices) = (primitive.TexCoords[0].ToArray(), primitive.Indices.ToArray());
            return 512
                * Enumerable
                    .Range(0, indices.Length)
                    .Max(i => Vector2.Distance(places[indices[i]], places[indices[i - (i % 3) + ((i + 1) % 3)]]));
        }
    }

    [Fact]
    public void Of_TheSameModelTwice_IsTheSameLayout()
    {
        TextureLayout one = TextureLayout.Of(Made("melt"), 512);
        TextureLayout two = TextureLayout.Of(Made("melt"), 512);

        Assert.Equal(one.Owners, two.Owners);
        Assert.Equal(
            one.Model.Meshes[0].Primitives[0].TexCoords[0].ToArray(),
            two.Model.Meshes[0].Primitives[0].TexCoords[0].ToArray()
        );
    }

    [Fact]
    public void Of_KeepsWhatElseItsPointsHave()
    {
        Model old = Figure(
            [Vector3.Zero, Vector3.UnitX, new(1, 1, 0), new(1, 1, -1)],
            // Two triangles that meet at a right angle: the points of their edge are there twice afterwards.
            [0, 1, 2, 1, 3, 2]
        );

        Model model = TextureLayout.Of(old, 64).Model;

        MeshPrimitive before = old.Meshes[0].Primitives[0];
        MeshPrimitive after = model.Meshes[0].Primitives[0];
        Assert.Equal(6, after.Positions.Length);
        Assert.Equal(2, after.TexCoords.Count);
        for (int i = 0; i < 6; i++)
        {
            (int was, int now) = ((int)before.Indices.Span[i], (int)after.Indices.Span[i]);
            Assert.Equal(before.Positions.Span[was], after.Positions.Span[now]);
            Assert.Equal(before.TexCoords[0].Span[was], after.TexCoords[1].Span[now]);
            Assert.Equal(before.Colors.Span[was], after.Colors.Span[now]);
            Assert.Equal(before.Targets[0].PositionDeltas.Span[was], after.Targets[0].PositionDeltas.Span[now]);
        }

        Assert.Equal(new TextureSlot(0, 1), model.Materials[0].BaseColorTexture);
    }

    [Fact]
    public void Of_MorePiecesThanTheSheetHolds_IsRefusedInWords()
    {
        Vector3[] positions =
        [
            .. Enumerable.Range(0, 400).SelectMany(i => (Vector3[])[new(i, 0, 0), new(i + 0.5f, 0, 0), new(i, 0.5f, 0)]),
        ];
        Model loose = Figure(positions, [.. Enumerable.Range(0, positions.Length).Select(i => (uint)i)]);

        var error = Assert.Throws<ModelLimitExceededException>(() => TextureLayout.Of(loose, 64));

        Assert.Contains("400 pieces", error.Message, StringComparison.Ordinal);
        Assert.Equal(400, TextureLayout.Of(loose, 512).Pieces);
    }

    [Fact]
    public void Of_ATrianglesPointInALine_IsNoTrouble()
    {
        TextureLayout layout = TextureLayout.Of(Figure([Vector3.Zero, Vector3.UnitX, 2 * Vector3.UnitX], [0, 1, 2]), 64);

        Assert.Equal(1, layout.Pieces);
        Assert.Throws<ArgumentException>(() => TextureLayout.Of(new Model()));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(1e30f)]
    public void Of_APointThatIsNoPlace_DoesNotSpoilTheRest(float wrong)
    {
        Vector3[] square = [Vector3.Zero, Vector3.UnitX, new(1, 1, 0), Vector3.UnitY];
        TextureLayout right = TextureLayout.Of(Figure(square, [0, 1, 2, 0, 2, 3]), 256);

        TextureLayout layout = TextureLayout.Of(Figure([.. square, new(0, wrong, 0)], [0, 1, 2, 0, 2, 3, 2, 3, 4]), 256);

        Assert.InRange(layout.TexelsPerMetre, right.TexelsPerMetre * 0.8, right.TexelsPerMetre);
        Assert.Equal(2, layout.Pieces);
        Assert.All(layout.Model.Meshes[0].Primitives[0].TexCoords[0].ToArray(), at => Assert.InRange(at.X + at.Y, 0, 2));
    }

    [Fact]
    public void Of_Cancelled_Stops() =>
        Assert.ThrowsAny<OperationCanceledException>(() =>
            TextureLayout.Of(Made("box"), 512, cancellationToken: new CancellationToken(true))
        );

    private static Model Made(string name) =>
        name switch
        {
            "box" => new MadeFigure().Box("box", -10, 30, -5, 5, 0, 100).Build(),
            "ball" => new MadeFigure().Oval("ball", 0, 0, 50, 60, 50, 60).Build(),
            "stairs" => Stairs(),
            _ => FigureBuilder
                .Build(
                    FigureFile.Read(
                        Encoding.UTF8.GetBytes(
                            """
                            { "dlender": 1, "views": { "metresPerDot": 0.01, "groundRow": 200 }, "parts": [
                            """
                                + FigureFormat.Page("melt").Split("Example, as it stands in parts:\n")[1]
                                + "] }"
                        ),
                        _ => ByteSource.FromMemory(default)
                    )
                )
                .Model,
        };

    /// <summary>A ramp that winds round three times: seen from above, where all of it faces, it lies over itself.</summary>
    private static Model Stairs()
    {
        const int Steps = 90;
        var positions = new List<Vector3>();
        var indices = new List<uint>();
        for (int i = 0; i <= Steps; i++)
        {
            (float sin, float cos) = MathF.SinCos(i * MathF.Tau * 3 / Steps);
            positions.AddRange([new(cos, i * 0.02f, sin), new(3 * cos, i * 0.02f, 3 * sin)]);
            if (i == Steps)
                break;
            uint at = (uint)(2 * i);
            indices.AddRange([at, at + 2, at + 1, at + 1, at + 2, at + 3]);
        }

        return Figure([.. positions], [.. indices]);
    }

    private static Model Figure(Vector3[] positions, uint[] indices) =>
        new()
        {
            Nodes = [new ModelNode { Name = "figure", Mesh = 0 }],
            SceneRoots = [0],
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = positions,
                            TexCoords = [positions.Select(p => new Vector2(p.X, p.Y)).ToArray()],
                            Colors = positions.Select(p => new Vector4(p, 1)).ToArray(),
                            Targets = [new MorphTarget { PositionDeltas = positions.Select(p => p * 2).ToArray() }],
                            Indices = indices,
                            Material = 0,
                        },
                    ],
                },
            ],
            Materials = [new ModelMaterial { BaseColorTexture = new TextureSlot(0, 0) }],
            Textures = [new ModelTexture(null, TextureSampler.Default)],
        };
}
