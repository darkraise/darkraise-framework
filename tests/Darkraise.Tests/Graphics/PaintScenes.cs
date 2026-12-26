using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Graphics;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Tests.Graphics;

/// <summary>The scenes of <c>tools/graphics/paint_reference.py</c> with the colours Skia gives rows 1, 5, 9 and so on.</summary>
internal sealed record PaintScene(int Width, int Height, Paint Paint, PaintBlend? Blend, GradientStop[] Stops, ushort[] Expected)
{
    internal static IReadOnlyDictionary<string, PaintScene> All { get; } = Read();

    /// <summary>The picture the image scenes paint with; <c>picture()</c> in the script has the same formula.</summary>
    internal static PixelBuffer Picture()
    {
        PixelBuffer picture = PixelBuffer.Allocate(9, 7, PixelFormat.Rgba8);
        for (int y = 0; y < 7; y++)
        {
            Span<byte> row = picture.GetRow(0, y);
            for (int x = 0; x < 9; x++)
            {
                row[x * 4] = (byte)((x * 83) + (y * 31));
                row[(x * 4) + 1] = (byte)((x * 29) + (y * 121));
                row[(x * 4) + 2] = (byte)((x * 7) + (y * 53));
                row[(x * 4) + 3] = (byte)(255 - (((x * 59) + (y * 17)) % 200));
            }
        }

        return picture;
    }

    private static Dictionary<string, PaintScene> Read()
    {
        string folder = Path.Combine(VerificationAssets.LocateRoot(), "graphics", "paints");
        using var colors = new GZipStream(File.OpenRead(Path.Combine(folder, "colors.bin.gz")), CompressionMode.Decompress);
        var scenes = new Dictionary<string, PaintScene>();
        string text = File.ReadAllText(Path.Combine(folder, "scenes.txt"));
        foreach (string scene in text.Split("scene ", StringSplitOptions.RemoveEmptyEntries))
        {
            string[] lines = scene.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            string[] head = lines[0].Split(' ');
            double[] m = [.. lines[1].Split(' ').Skip(1).Select(Number)];
            string[] p = lines[2].Split(' ');
            GradientStop[] stops = [.. lines[3..].Select(Stop)];
            PaintBlend? blend = p[0] == "blend" ? Enum.Parse<PaintBlend>(p[1]) : null;
            Paint paint = blend is null ? Create(p, stops) : new SolidPaint(Vector4.Zero);
            int width = int.Parse(head[1], CultureInfo.InvariantCulture),
                height = int.Parse(head[2], CultureInfo.InvariantCulture);
            ushort[] expected = new ushort[width * (height / 4) * 4];
            colors.ReadExactly(MemoryMarshal.AsBytes(expected.AsSpan()));
            paint = paint.WithMatrix(new Matrix3x2D(m[0], m[1], m[2], m[3], m[4], m[5]));
            scenes.Add(head[0], new PaintScene(width, height, paint, blend, stops, expected));
        }

        return scenes;
    }

    private static Paint Create(string[] p, GradientStop[] stops)
    {
        if (p[0] == "image")
        {
            using PixelBuffer picture = Picture();
            return new ImagePaint(
                picture,
                Enum.Parse<TileMode>(p[1]),
                Enum.Parse<TileMode>(p[2]),
                Enum.Parse<ImageSampling>(p[3])
            );
        }

        double[] n = [.. p[1..^1].Select(Number)];
        var spread = Enum.Parse<GradientSpread>(p[^1]);
        return p[0] switch
        {
            "linear" => new LinearGradientPaint(new PointD(n[0], n[1]), new PointD(n[2], n[3]), stops, spread),
            "radial" => new RadialGradientPaint(new PointD(n[0], n[1]), n[2], new PointD(n[3], n[4]), n[5], stops, spread),
            _ => new ConicGradientPaint(new PointD(n[0], n[1]), stops, n[2], n[3], spread),
        };
    }

    private static GradientStop Stop(string line)
    {
        double[] n = [.. line.Split(' ').Skip(1).Select(Number)];
        return new GradientStop(n[0], new Vector4((float)n[1], (float)n[2], (float)n[3], (float)n[4]) / 255);
    }

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);
}
