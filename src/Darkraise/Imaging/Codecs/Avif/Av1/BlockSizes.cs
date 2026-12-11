// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/enums.h, av1/common/common_data.h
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

    private static ReadOnlySpan<byte> Wide => [4, 4, 8, 8, 8, 16, 16, 16, 32, 32, 32, 64, 64, 64, 128, 128, 4, 16, 8, 32, 16, 64];

    private static ReadOnlySpan<byte> High => [4, 8, 4, 8, 16, 8, 16, 32, 16, 32, 64, 32, 64, 128, 64, 128, 16, 4, 32, 8, 64, 16];

    internal static int Width(BlockSize size) => Wide[(int)size];

    internal static int Height(BlockSize size) => High[(int)size];

    // mi_size_wide and mi_size_high: the sides in 4x4 units.
    internal static int MiWidth(BlockSize size) => Wide[(int)size] >> 2;

    internal static int MiHeight(BlockSize size) => High[(int)size] >> 2;

    internal static int MiWidthLog2(BlockSize size) => System.Numerics.BitOperations.Log2((uint)MiWidth(size));

    internal static int MiHeightLog2(BlockSize size) => System.Numerics.BitOperations.Log2((uint)MiHeight(size));
}
