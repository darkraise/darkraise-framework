using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Benchmarks.Rows;

// A 6000x4000 gradient PNG for the PNG rows: the reference 24 MP canvas is white and would encode to almost nothing.
internal static class SyntheticPng24
{
    public const int Width = 6000;
    public const int Height = 4000;

    public static string Write(int width, int height)
    {
        string path = Path.Combine(Path.GetTempPath(), $"df-pngbench-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(path, PngBuilder.FromBgra8(SyntheticImage.Bgra8(width, height, seed: 11), new SizeI(width, height)));
        return path;
    }
}
