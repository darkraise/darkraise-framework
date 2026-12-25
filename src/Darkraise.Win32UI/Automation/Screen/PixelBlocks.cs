using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>
/// Sums and averages of an image's blocks of pixels. A block of level n is 2^n pixels on a side, 16 at most, so the sum
/// of each of its channels fits the 16-bit lane it has in a <see cref="ulong"/>.
/// </summary>
internal static class PixelBlocks
{
    internal const int LargestLevel = 4;

    /// <summary>The sums of a block that holds a pixel whose alpha is 0.</summary>
    internal const ulong Transparent = ulong.MaxValue;

    // Elements after the last average, so that a vector of 4 can start at any of them.
    const int Spare = 3;

    /// <summary>The sums of the level 0 block at each pixel: the pixel itself, or <see cref="Transparent"/>.</summary>
    internal static ulong[] Sums(ImageData image) => Array.ConvertAll(image.Pixels, p => (p >> 24) == 0 ? Transparent : Lanes(p));

    /// <summary>Turns the sums of the blocks of the level below that start at each pixel into those of <paramref name="level"/>.</summary>
    internal static void SumUp(ulong[] sums, int width, int level)
    {
        var block = 1 << level;
        var (right, down) = (block / 2, block / 2 * width);
        // In place: the blocks still to come are made of sums at or after their own pixel.
        for (var y = 0; y <= sums.Length / width - block; y++)
        {
            for (var x = 0; x <= width - block; x++)
            {
                var i = y * width + x;
                var (a, b, c, d) = (sums[i], sums[i + right], sums[i + down], sums[i + down + right]);
                var transparent = a == Transparent || b == Transparent || c == Transparent || d == Transparent;
                sums[i] = transparent ? Transparent : a + b + c + d;
            }
        }
    }

    /// <summary>
    /// Whether the blocks of <paramref name="level"/> that lie side by side from an offset on hold at least
    /// <paramref name="fewest"/> without a transparent pixel, whatever the offset. <paramref name="sums"/> are those of the
    /// level below.
    /// </summary>
    internal static bool HasWhole(ulong[] sums, int width, int level, int fewest)
    {
        var block = 1 << level;
        var (right, down) = (block / 2, block / 2 * width);
        var whole = new int[block * block];
        for (var y = 0; y <= sums.Length / width - block; y++)
        {
            for (var x = 0; x <= width - block; x++)
            {
                var i = y * width + x;
                if (
                    sums[i] != Transparent
                    && sums[i + right] != Transparent
                    && sums[i + down] != Transparent
                    && sums[i + down + right] != Transparent
                )
                    whole[(y & (block - 1)) * block + (x & (block - 1))]++;
            }
            if ((y & (block - 1)) == block - 1 && whole.Min() >= fewest)
                return true;
        }
        return false;
    }

    /// <summary>The colour of a block with these sums: the average of each channel, rounded to nearest.</summary>
    internal static uint Average(ulong sums, int level)
    {
        var half = 0x0000_0001_0001_0001UL * ((1UL << (2 * level)) / 2);
        var averages = (sums + half) >> (2 * level);
        return (uint)((averages & 0xFF) | ((averages >> 8) & 0xFF00) | ((averages >> 16) & 0xFF0000));
    }

    /// <summary>The colour of each block of the image, row by row; pixels right of and below the last whole block are left out.</summary>
    internal static uint[] Averages(ImageData image, int level)
    {
        var block = 1 << level;
        var (width, height) = (image.Width / block, image.Height / block);
        var averages = new uint[width * height + Spare];
        var sums = new Vector128<ushort>[width];
        for (var y = 0; y < height; y++)
        {
            Array.Clear(sums);
            for (var row = y * block; row < (y + 1) * block; row++)
            {
                // Two pixels at a time, one in each half of a vector.
                var pairs = MemoryMarshal.Cast<uint, ulong>(image.Pixels.AsSpan(row * image.Width, width * block));
                for (var x = 0; x < width; x++)
                {
                    var sum = sums[x];
                    foreach (var pair in pairs.Slice(x * (block / 2), block / 2))
                        sum += Vector128.WidenLower(Vector128.CreateScalar(pair).AsByte());
                    sums[x] = sum;
                }
            }
            for (var x = 0; x < width; x++)
                averages[y * width + x] = Average(Vector128.Sum(sums[x].AsUInt64()), level);
        }
        return averages;
    }

    // Blue, green and red, each in a lane of its own.
    static ulong Lanes(uint pixel) => (pixel & 0xFF) | ((ulong)(pixel & 0xFF00) << 8) | ((ulong)(pixel & 0xFF0000) << 16);
}
