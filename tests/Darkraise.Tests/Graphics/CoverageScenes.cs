using System.Globalization;
using System.IO.Compression;
using Darkraise.Graphics;
using Darkraise.Imaging.Testing;

namespace Darkraise.Tests.Graphics;

/// <summary>The scenes of <c>tools/graphics/coverage_reference.py</c> with FreeType's coverage of each.</summary>
internal sealed record CoverageScene(string Name, int Width, int Height, FillRule Rule, GraphicsPath Outline, byte[] Expected)
{
    internal static IReadOnlyDictionary<string, CoverageScene> All { get; } = Read();

    private static Dictionary<string, CoverageScene> Read()
    {
        string folder = Path.Combine(VerificationAssets.LocateRoot(), "graphics", "coverage");
        using var coverage = new GZipStream(File.OpenRead(Path.Combine(folder, "coverage.bin.gz")), CompressionMode.Decompress);
        var scenes = new Dictionary<string, CoverageScene>();
        string text = File.ReadAllText(Path.Combine(folder, "scenes.txt"));
        foreach (string scene in text.Split("scene ", StringSplitOptions.RemoveEmptyEntries))
        {
            string[] lines = scene.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            string[] head = lines[0].Split(' ');
            int width = int.Parse(head[1], CultureInfo.InvariantCulture),
                height = int.Parse(head[2], CultureInfo.InvariantCulture);
            var path = new PathBuilder();
            foreach (string line in lines[1..])
            {
                double[] p = [.. line[2..].Split(' ').Select(n => int.Parse(n, CultureInfo.InvariantCulture) / 64.0)];
                _ = line[0] switch
                {
                    'M' => path.MoveTo(p[0], p[1]),
                    'L' => path.LineTo(p[0], p[1]),
                    'Q' => path.QuadraticTo(p[0], p[1], p[2], p[3]),
                    _ => path.CubicTo(p[0], p[1], p[2], p[3], p[4], p[5]),
                };
            }

            byte[] expected = new byte[width * height];
            coverage.ReadExactly(expected);
            FillRule rule = head[3] == "evenodd" ? FillRule.EvenOdd : FillRule.NonZero;
            scenes.Add(head[0], new CoverageScene(head[0], width, height, rule, path.ToPath(), expected));
        }

        return scenes;
    }
}
