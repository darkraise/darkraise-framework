using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Testing.Quality;

// The part of a float plane in use. The stride is a multiple of the lanes, so every row can be read as whole vectors.
internal readonly record struct PlaneSize(int Width, int Height, int Stride)
{
    public const int Lanes = 8;

    public static PlaneSize Create(int width, int height) => new(width, height, (width + Lanes - 1) & -Lanes);

    // Halved with the remainder kept, in the same planes.
    public PlaneSize Half => this with { Width = (Width + 1) / 2, Height = (Height + 1) / 2 };

    public float[] Allocate() => new float[Stride * Height];

    public Span<float> Row(float[] plane, int y) => plane.AsSpan(y * Stride, Width);

    public Span<Vector256<float>> Vectors(float[] plane, int y) =>
        MemoryMarshal.Cast<float, Vector256<float>>(plane.AsSpan(y * Stride, (Width + Lanes - 1) & -Lanes));
}
