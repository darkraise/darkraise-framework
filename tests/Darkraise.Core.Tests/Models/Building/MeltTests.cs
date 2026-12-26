using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Editing;

namespace Darkraise.Tests.Models.Building;

public sealed class MeltTests
{
    private const string Tube = """{ "shape": "tube", "columns": 16, "path": [[0, 0, 50, 6], [0, 0, 100, 6], [0, 0, 150, 6]] }""";

    [Fact]
    public void TwoBallsInEachOther_BecomeOneClosedSkinOfTheRightVolume()
    {
        BuiltFigure figure = Figures.Build(Melt(""" "size": 1.5, "triangles": 1200 """, Ball(0, 100, 20), Ball(20, 100, 20)));

        // Two balls less the lens they share.
        const double Truth = (2 * 4 * Math.PI / 3 * 8000) - (Math.PI * 100 * 400 / 12);
        MeshPrimitive mesh = figure.Mesh("a");
        Assert.Equal(1, Truth / mesh.Volume(), 0.02);
        Assert.Equal(1, PiecesOf(mesh));
        Assert.Empty(MeshFaults.Find(figure.Model).All);
        Assert.InRange(figure.Triangles, 1000, 1200);
    }

    [Fact]
    public void ThreeThinFingersSideBySide_StayApart()
    {
        BuiltFigure figure = Figures.Build(
            Melt(
                """ "size": 1.2, "triangles": 900 """,
                """{ "shape": "tube", "columns": 16, "path": [[-16, 0, 100, 8, 6], [16, 0, 100, 8, 6]], "up": [0, 1, 0] }""",
                Finger(-9.5),
                Finger(0),
                Finger(9.5)
            )
        );

        MeshPrimitive mesh = figure.Mesh("a");
        Vector3[] fingers = [.. figure.Dots("a").Where(p => p.Z > 115)];
        Assert.Equal(1, PiecesOf(mesh));
        Assert.Equal(150, fingers.Max(p => p.Z), 1.0);
        Assert.DoesNotContain(fingers, p => Math.Abs(Math.Abs(p.X) - 4.75) < 0.4);
        // Each is still as thick as it was typed.
        Assert.Equal(-13.5, fingers.Where(p => p.Z is > 125 and < 140).Min(p => p.X), 0.4);
        Assert.Empty(MeshFaults.Find(figure.Model).All);

        static string Finger(double x) =>
            $$"""{ "shape": "tube", "columns": 12, "path": [[{{Figures.Text(x)}}, 0, 100, 4], [{{Figures.Text(x)}}, 0, 150, 4]] }""";
    }

    [Fact]
    public void EveryPoint_HasItsPartAndTheNearestPlace()
    {
        BuiltFigure figure = Figures.Build(Melt(""" "triangles": 400 """, Tube));

        Assert.Equal("a", Assert.Single(figure.Parts).Name);
        Vector3[] dots = figure.Dots("a");
        Vector2[] places = figure.Mesh("a").TexCoords[0].ToArray();
        Assert.Equal(dots.Length, places.Length);
        for (int i = 0; i < dots.Length; i++)
        {
            Assert.Equal((dots[i].Z - 50) / 100, places[i].Y, 0.04f);
            if (dots[i].Z is < 55 or > 145)
                continue;
            // This tube's rows begin on the figure's right and go round over its back.
            double round = Math.Atan2(dots[i].Y, -dots[i].X) / Math.Tau;
            Assert.Equal(0, Math.IEEERemainder(round - places[i].X, 1), 0.03);
        }
    }

    [Fact]
    public void CellsMuchTooSmall_AreRefusedBeforeMemoryIsTaken()
    {
        string file = Figures.File(Melt(""" "size": 0.05 """, Ball(0, 100, 60), Ball(40, 100, 60)));
        long before = GC.GetAllocatedBytesForCurrentThread();

        var error = Assert.Throws<ModelLimitExceededException>(() => Figures.Read(file));

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 20_000_000);
        Assert.StartsWith("parts[0].size: ", error.Message, StringComparison.Ordinal);
        Assert.Contains("64000000", error.Message, StringComparison.Ordinal);
        string small = Figures.File(Melt(""" "size": 1.5 """, Tube));
        Assert.Throws<ModelLimitExceededException>(() => Figures.Read(small, new BuildLimits { MaxMeltCells = 1000 }));
    }

    [Theory]
    [InlineData("""{ "shape": "tube", "lids": false, "path": [[0, 0, 1, 1], [0, 0, 9, 1]] }""", "parts[0].pieces[1]: ", "closed")]
    [InlineData("""{ "shape": "melt", "pieces": [] }""", "parts[0].pieces[1].shape: ", "another")]
    [InlineData("""{ "shape": "tube", "name": "b", "path": [[0, 0, 1, 1], [0, 0, 9, 1]] }""", "parts[0].pieces[1].name: ", "")]
    [InlineData(
        """{ "shape": "tube", "path": [[0, 0, 1, 1], [0, 0, 9, 1]], "modifiers": [{ "kind": "mirror", "name": "b" }] }""",
        "parts[0].pieces[1].modifiers[0]: ",
        "whole part"
    )]
    public void APieceThatCannotMelt_IsRefusedAtItsPlace(string piece, string place, string word)
    {
        var error = Assert.ThrowsAny<Darkraise.Imaging.FileFormatException>(() =>
            Figures.Read(Figures.File(Melt(""" "size": 2 """, Tube, piece)))
        );

        Assert.StartsWith(place, error.Message, StringComparison.Ordinal);
        Assert.Contains(word, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSameFile_GivesTheSameBytes()
    {
        string part = Melt(""" "size": 2, "triangles": 300 """, Ball(0, 100, 20), Tube);

        Assert.Equal(Figures.Build(part).Glb(), Figures.Build(part).Glb());
    }

    [Fact]
    public void APointBetweenPieces_KeepsItsOwnPlaceRoundTheNearest()
    {
        string Finger(double x) =>
            $$"""{ "shape": "tube", "columns": 16, "path": [[{{Figures.Text(x)}}, 0, 90, 5], [{{Figures.Text(x)}}, 0, 150, 5]] }""";
        BuiltFigure figure = Figures.Build(
            Melt(
                """ "size": 1.2, "triangles": 600 """,
                """{ "shape": "tube", "columns": 16, "path": [[-20, 0, 90, 8], [20, 0, 90, 8]] }""",
                Finger(-12),
                Finger(0),
                Finger(12)
            )
        );

        Vector3[] dots = figure.Dots("a");
        Vector2[] places = figure.Mesh("a").TexCoords[0].ToArray();
        int seen = 0;
        for (int i = 0; i < dots.Length; i++)
        {
            Assert.InRange(places[i].X, 0, 1);
            if (dots[i].Z is < 104 or > 145)
                continue;
            seen++;
            double x = dots[i].X - (Math.Round(dots[i].X / 12) * 12);
            double round = Math.Atan2(dots[i].Y, -x) / Math.Tau;
            Assert.Equal(round < 0 ? round + 1 : round, places[i].X, 0.04);
        }

        Assert.True(seen > 60);
    }

    [Fact]
    public void ManyLayersInFewCells_TakeNoMoreMemory()
    {
        // The skin goes to and fro across each line through the cells 800 times.
        string path = string.Join(
            ", ",
            Enumerable.Range(0, 800).Select(i => $"[{Figures.Text(i * 0.01)}, 0, 0, {(i % 2 == 0 ? 1 : 100)}]")
        );
        FigureFile file = Figures.Read(
            Figures.File(
                Melt(""" "size": 4, "join": 0 """, $$"""{ "shape": "tube", "columns": 3, "steps": 1, "path": [{{path}}] }""")
            )
        );
        long before = GC.GetAllocatedBytesForCurrentThread();

        FigureBuilder.Build(file);

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 10_000_000);
    }

    [Fact]
    public void BringingTheSkinDown_CanBeStopped()
    {
        ModelMesh ball = Figures
            .Build(Melt(""" "size": 1.2 """, """{ "shape": "tube", "columns": 16, "path": [[0, 0, 90, 8], [0, 0, 120, 8]] }"""))
            .Model.Meshes[0];

        Assert.ThrowsAny<OperationCanceledException>(() =>
            Decimator.Simplify(new Model { Meshes = [ball] }, 0, 0.5f, new CancellationToken(true))
        );
    }

    private static string Melt(string keys, params ReadOnlySpan<string> pieces) =>
        $$"""{ "name": "a", "shape": "melt", {{keys}}, "pieces": [ {{string.Join(", ", pieces)}} ] }""";

    /// <summary>A ball around x and row.</summary>
    private static string Ball(double x, double row, double radius)
    {
        var rows = new List<string>();
        var at = new List<string>();
        for (int i = 1; i < 24; i++)
        {
            (double sin, double cos) = Math.SinCos(Math.PI * i / 24);
            string r = Figures.Text(Math.Round(row - (cos * radius), 3));
            (double from, double to, double deep) = (x - (sin * radius), x + (sin * radius), sin * radius);
            rows.Add(
                $"\"{r}\": [{Figures.Text(from)}, {Figures.Text(to)}, {Figures.Text(-deep)}, {Figures.Text(deep)}, null, 2, 2]"
            );
            at.Add(r);
        }

        return $$"""
            { "shape": "loft", "columns": 48, "at": [{{string.Join(", ", at)}}], "rows": { {{string.Join(", ", rows)}} } }
            """;
    }

    /// <summary>How many skins that do not touch a mesh has; points at one place are one.</summary>
    private static int PiecesOf(MeshPrimitive mesh)
    {
        Vector3[] positions = mesh.Positions.ToArray();
        var numbers = new Dictionary<Vector3, int>();
        foreach (Vector3 position in positions)
            numbers.TryAdd(position, numbers.Count);
        int[] group = [.. Enumerable.Range(0, numbers.Count)];
        uint[] indices = mesh.Indices.ToArray();
        for (int i = 0; i < indices.Length; i++)
            group[Root(numbers[positions[indices[i]]])] = Root(numbers[positions[indices[i - (i % 3)]]]);
        return group.Where((root, i) => root == i).Count();

        int Root(int i)
        {
            while (group[i] != i)
                i = group[i];
            return i;
        }
    }
}
