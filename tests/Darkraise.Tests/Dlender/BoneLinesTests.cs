using System.Numerics;
using Darkraise.Dlender;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Polygons;
using Darkraise.Models.Rendering;

namespace Darkraise.Tests.Dlender;

/// <summary>The bones that <c>dlender mesh</c> draws over a picture.</summary>
public sealed class BoneLinesTests
{
    // One metre high and seen from before, so that a place's x and z are shares of the picture from its middle.
    private static readonly ModelCamera Camera = new() { ParallelHeight = 1 };

    [Fact]
    public void ALine_FillsWhatIsNearIt_AndNothingElse()
    {
        const int Size = 400;
        // Steep, flat, upright, level, and one that begins outside.
        Vector2[] at =
        [
            new(-0.4f, -0.4f),
            new(-0.3f, 0.41f),
            new(0.42f, 0.33f),
            new(0.42f, -0.2f),
            new(-0.1f, -0.2f),
            new(0.9f, 0.7f),
        ];
        using var picture = PixelBuffer.Allocate(Size, Size, PixelFormat.Bgra8);

        BoneLines.Draw(picture, Camera, Chain(at), CancellationToken.None);

        // Lines are a dot thick and joints 1.6 to each side, both with a rim of one.
        Vector2[] dots = [.. at.Select(place => new Vector2((place.X + 0.5f) * Size, (0.5f - place.Y) * Size))];
        for (int y = 0; y < Size; y++)
        {
            ReadOnlySpan<byte> row = picture.GetRow(0, y);
            for (int x = 0; x < Size; x++)
            {
                var dot = new Vector2(x + 0.5f, y + 0.5f);
                float over = MathF.Min(
                    dots.Min(joint => Vector2.Distance(dot, joint)) - 2.6f,
                    dots.Skip(1).Zip(dots, (to, from) => Away(dot, from, to)).Min() - 1.5f
                );
                if (MathF.Abs(over) > 0.01f)
                    Assert.True(over < 0 == (row[(4 * x) + 3] != 0), $"{x}, {y}: {over}");
            }
        }
    }

    [Fact]
    public void AStop_IsHeard()
    {
        using var picture = PixelBuffer.Allocate(16, 16, PixelFormat.Bgra8);

        Assert.Throws<OperationCanceledException>(() =>
            BoneLines.Draw(picture, Camera, Chain([Vector2.Zero]), new CancellationToken(canceled: true))
        );
    }

    private static PolygonSkin Chain(Vector2[] at) =>
        new()
        {
            Bones =
            [
                .. at.Select(
                    (place, i) => new PolygonBone($"b{i}", i - 1, new Vector3(place.X, 0, place.Y), Quaternion.Identity)
                ),
            ],
            Weights = ReadOnlyMemory<JointInfluences>.Empty,
        };

    private static float Away(Vector2 dot, Vector2 from, Vector2 to)
    {
        float share = Math.Clamp(Vector2.Dot(dot - from, to - from) / Vector2.DistanceSquared(from, to), 0, 1);
        return Vector2.Distance(dot, Vector2.Lerp(from, to, share));
    }
}
