using System.Text;
using Darkraise.Dlender;
using Darkraise.Models.Building;

namespace Darkraise.Tests.Dlender;

/// <summary>What <c>dlender build</c> holds in memory while it makes many variants, on a thin pole of many triangles.</summary>
[Collection(DlenderBuildVariantMemoryCollectionDefinition.Name)]
public sealed class DlenderBuildVariantMemoryTests : IDisposable
{
    // Thin, so that its pictures are small beside itself.
    private const string Pole = """
        { "dlender": 1, "name": "pole", "views": { "metresPerDot": 0.01, "groundRow": 220 }, "named": { "wide": "=any(1, 2)" },
          "parts": [{ "name": "pole", "colour": "#AA5533", "shape": "loft", "columns": 128, "steps": 200, "rows": {
            "0": ["=-wide", "=wide", -2, 2], "220": ["=-wide", "=wide", -2, 2] } }] }
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("dlender-figures-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Sixteen_hold_about_what_two_hold()
    {
        string path = Path.Combine(_folder, "pole.json");
        File.WriteAllText(path, Pole);
        var held = new List<long>();
        using var progress = new OnLine(() => held.Add(GC.GetTotalMemory(forceFullCollection: true)));
        using var output = new StringWriter();

        int code = DlenderProgram.Run(
            ["build", path, "--only", "pole", "--out", Path.Combine(_folder, "out"), "--seeds", "1-16"],
            output,
            progress,
            CancellationToken.None
        );

        Assert.True(code == 0, output.ToString());
        Assert.Equal(16, held.Count);
        // Counted and not measured: what other tests left is freed at any time. It takes more than these, so the bar is no easier.
        long one = FigureBuilder
            .Build(FigureFile.Read(Encoding.UTF8.GetBytes(Pole), _ => throw new FileNotFoundException()))
            .Model.Meshes.SelectMany(mesh => mesh.Primitives)
            .Sum(part => ((long)(part.Positions.Length + part.Normals.Length) * 12) + ((long)part.Indices.Length * 4));
        Assert.InRange(one, 1 << 20, 2 << 20);
        // Of each variant its small picture and its answer stay, and not the figure.
        Assert.True(
            held[15] - held[1] < 14 * one / 2,
            $"a figure takes {one >> 10} KB; held after each: {string.Join(", ", held.Select(bytes => bytes >> 10))}"
        );
    }
}

/// <summary>What is held in memory is measured with nothing beside it.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DlenderBuildVariantMemoryCollectionDefinition
{
    public const string Name = "DlenderBuildVariantMemory";
}
