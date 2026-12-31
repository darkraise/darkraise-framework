using System.Globalization;
using System.IO.Compression;
using Darkraise.Graphics;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;

namespace Darkraise.Tests.Graphics;

/// <summary>The scenes of <c>tools/graphics/stroke_reference.py</c> with the coverage of Skia's outline of each.</summary>
internal sealed record StrokeScene(int Width, int Height, Stroke Pen, Matrix3x2D Matrix, GraphicsPath Outline, byte[] Expected)
{
    internal static IReadOnlyDictionary<string, StrokeScene> All { get; } = Read();

    private static Dictionary<string, StrokeScene> Read()
    {
        string folder = Path.Combine(VerificationAssets.LocateRoot(), "graphics", "strokes");
        using var coverage = new GZipStream(File.OpenRead(Path.Combine(folder, "coverage.bin.gz")), CompressionMode.Decompress);
        var scenes = new Dictionary<string, StrokeScene>();
        string text = File.ReadAllText(Path.Combine(folder, "scenes.txt"));
        foreach (string scene in text.Split("scene ", StringSplitOptions.RemoveEmptyEntries))
        {
            string[] lines = scene.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            string[] head = lines[0].Split(' '),
                pen = lines[1].Split(' ');
            double[] m = Numbers(lines[2]);
            var path = new PathBuilder();
            foreach (string line in lines[3..])
            {
                double[] p = Numbers(line);
                _ = line[0] switch
                {
                    'M' => path.MoveTo(p[0], p[1]),
                    'L' => path.LineTo(p[0], p[1]),
                    'Q' => path.QuadraticTo(p[0], p[1], p[2], p[3]),
                    'C' => path.CubicTo(p[0], p[1], p[2], p[3], p[4], p[5]),
                    _ => path.Close(),
                };
            }

            int width = int.Parse(head[1], CultureInfo.InvariantCulture),
                height = int.Parse(head[2], CultureInfo.InvariantCulture);
            byte[] expected = new byte[width * height];
            coverage.ReadExactly(expected);
            var stroke = new Stroke(Number(pen[1]))
            {
                Cap = Enum.Parse<LineCap>(pen[2], ignoreCase: true),
                Join = Enum.Parse<LineJoin>(pen[3], ignoreCase: true),
                MiterLimit = Number(pen[4]),
                DashOffset = Number(pen[5]),
                Dashes = pen[6] == "-" ? [] : [.. pen[6].Split(',').Select(Number)],
            };
            var matrix = new Matrix3x2D(m[0], m[1], m[2], m[3], m[4], m[5]);
            scenes.Add(head[0], new StrokeScene(width, height, stroke, matrix, path.ToPath(), expected));
        }

        return scenes;
    }

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    private static double[] Numbers(string line) => [.. line.Split(' ').Skip(1).Select(Number)];
}
