// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/enums.h, av1/common/common_data.h, av1/common/common_data.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Avif.Av1;

// BLOCK_SIZE, in libaom's order.
internal enum BlockSize
{
    Block4x4,
    Block4x8,
    Block8x4,
    Block8x8,
    Block8x16,
    Block16x8,
    Block16x16,
    Block16x32,
    Block32x16,
    Block32x32,
    Block32x64,
    Block64x32,
    Block64x64,
    Block64x128,
    Block128x64,
    Block128x128,
    Block4x16,
    Block16x4,
    Block8x32,
    Block32x8,
    Block16x64,
    Block64x16,
}

// PARTITION_TYPE, in libaom's order.
internal enum PartitionType
{
    None,
    Horz,
    Vert,
    Split,
    HorzA,
    HorzB,
    VertA,
    VertB,
    Horz4,
    Vert4,
}

// common_data.h's block size tables.
internal static class BlockSizes
{
    // BLOCK_SIZES: the square and 2:1 sizes, before the 4:1 ones.
    internal const int SquareAndHalfCount = 16;

    // BLOCK_SIZES_ALL.
    internal const int Count = 22;

    private static ReadOnlySpan<byte> Wide => [4, 4, 8, 8, 8, 16, 16, 16, 32, 32, 32, 64, 64, 64, 128, 128, 4, 16, 8, 32, 16, 64];

    private static ReadOnlySpan<byte> High => [4, 8, 4, 8, 16, 8, 16, 32, 16, 32, 64, 32, 64, 128, 64, 128, 16, 4, 32, 8, 64, 16];

    internal static int Width(BlockSize size) => Wide[(int)size];

    internal static int Height(BlockSize size) => High[(int)size];

    // mi_size_wide and mi_size_high: the sides in 4x4 units.
    internal static int MiWidth(BlockSize size) => Wide[(int)size] >> 2;

    internal static int MiHeight(BlockSize size) => High[(int)size] >> 2;

    internal static int MiWidthLog2(BlockSize size) => System.Numerics.BitOperations.Log2((uint)MiWidth(size));

    internal static int MiHeightLog2(BlockSize size) => System.Numerics.BitOperations.Log2((uint)MiHeight(size));

    // The block size whose sides are width and height.
    internal static BlockSize FromSides(int width, int height)
    {
        for (int i = 0; i < Wide.Length; i++)
        {
            if (Wide[i] == width && High[i] == height)
                return (BlockSize)i;
        }

        throw new ArgumentException($"AV1 has no {width}x{height} block.", nameof(width));
    }

    // av1_ss_size_lookup: a plane's block at the subsampling, null where libaom has BLOCK_INVALID.
    internal static BlockSize? PlaneSize(BlockSize size, int subX, int subY)
    {
        byte plane = SubsampledSizes[((int)size * 2 + subX) * 2 + subY];
        return plane == Invalid ? null : (BlockSize)plane;
    }

    private const byte Invalid = 255;

    // av1_ss_size_lookup[BLOCK_SIZES_ALL][ss_x][ss_y].
    // csharpier-ignore
    private static ReadOnlySpan<byte> SubsampledSizes =>
    [
        0, 0, 0, 0,
        1, 0, Invalid, 0,
        2, Invalid, 0, 0,
        3, 2, 1, 0,
        4, 3, Invalid, 1,
        5, Invalid, 3, 2,
        6, 5, 4, 3,
        7, 6, Invalid, 4,
        8, Invalid, 6, 5,
        9, 8, 7, 6,
        10, 9, Invalid, 7,
        11, Invalid, 9, 8,
        12, 11, 10, 9,
        13, 12, Invalid, 10,
        14, Invalid, 12, 11,
        15, 14, 13, 12,
        16, 1, Invalid, 1,
        17, Invalid, 2, 2,
        18, 4, Invalid, 16,
        19, Invalid, 5, 17,
        20, 7, Invalid, 18,
        21, Invalid, 8, 19,
    ];
}
