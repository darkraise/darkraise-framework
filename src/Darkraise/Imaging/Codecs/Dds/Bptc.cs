using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.Dds;

// BC6H and BC7 blocks. Ported from bcdec by Sergii Kudlai (https://github.com/iOrange/bcdec, MIT or Unlicense; see
// THIRD-PARTY-NOTICES.md), whose partition tables correct the mistakes of the Khronos BPTC tables. Each partition table
// entry is a subset index, with 0x80 set on a subset's anchor (fix-up) pixel, which stores one index bit less.
internal static class Bptc
{
    internal static ReadOnlySpan<byte> Weights2 => [0, 21, 43, 64];
    internal static ReadOnlySpan<byte> Weights3 => [0, 9, 18, 27, 37, 46, 55, 64];
    internal static ReadOnlySpan<byte> Weights4 => [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64];

    // Colour and alpha endpoint bits of BC7's eight modes.
    private static ReadOnlySpan<byte> Bc7ColourBits => [4, 6, 5, 7, 5, 7, 7, 5];
    private static ReadOnlySpan<byte> Bc7AlphaBits => [0, 0, 0, 0, 6, 8, 7, 5];

    // Modes 0, 1, 3, 6 and 7 have P-bits.
    private const int Bc7ModesWithPBits = 0b11001011;

    // Endpoint bits of BC6H's fourteen modes: the base, then the red, green and blue deltas.
    private static ReadOnlySpan<byte> Bc6BaseBits => [10, 7, 11, 11, 11, 9, 8, 8, 8, 6, 10, 11, 12, 16];
    private static ReadOnlySpan<byte> Bc6RedBits => [5, 6, 5, 4, 4, 5, 6, 5, 5, 6, 10, 9, 8, 4];
    private static ReadOnlySpan<byte> Bc6GreenBits => [5, 6, 4, 5, 4, 5, 5, 6, 5, 6, 10, 9, 8, 4];
    private static ReadOnlySpan<byte> Bc6BlueBits => [5, 6, 4, 4, 5, 5, 5, 5, 6, 6, 10, 9, 8, 4];

    // Shared with Bc7Encoder: per partition, 16 bytes of subset (low bits) and anchor flag (0x80).
    internal static ReadOnlySpan<byte> TwoSubsets =>
        [
            128,
            0,
            1,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            1,
            129,
            128,
            0,
            0,
            1,
            0,
            0,
            0,
            1,
            0,
            0,
            0,
            1,
            0,
            0,
            0,
            129,
            128,
            1,
            1,
            1,
            0,
            1,
            1,
            1,
            0,
            1,
            1,
            1,
            0,
            1,
            1,
            129,
            128,
            0,
            0,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            1,
            1,
            0,
            1,
            1,
            129,
            128,
            0,
            0,
            0,
            0,
            0,
            0,
            1,
            0,
            0,
            0,
            1,
            0,
            0,
            1,
            129,
            128,
            0,
            1,
            1,
            0,
            1,
            1,
            1,
            0,
            1,
            1,
            1,
            1,
            1,
            1,
            129,
            128,
            0,
            0,
            1,
            0,
            0,
            1,
            1,
            0,
            1,
            1,
            1,
            1,
            1,
            1,
            129,
            128,
            0,
            0,
            0,
            0,
            0,
            0,
            1,
            0,
            0,
            1,
            1,
            0,
            1,
            1,
            129,
            128,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            1,
            0,
            0,
            1,
            129,
            128,
            0,
            1,
            1,
            0,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            129,
            128,
            0,
            0,
            0,
            0,
            0,
            0,
            1,
            0,
            1,
            1,
            1,
            1,
            1,
            1,
            129,
            128,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            1,
            0,
            1,
            1,
            129,
            128,
            0,
            0,
            1,
            0,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            129,
            128,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            129,
            128,
            0,
            0,
            0,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            129,
            128,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            1,
            1,
            1,
            129,
            128,
            0,
            0,
            0,
            1,
            0,
            0,
            0,
            1,
            1,
            1,
            0,
            1,
            1,
            1,
            129,
            128,
            1,
            129,
            1,
            0,
            0,
            0,
            1,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            128,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            129,
            0,
            0,
            0,
            1,
            1,
            1,
            0,
            128,
            1,
            129,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            0,
            1,
            0,
            0,
            0,
            0,
            128,
            0,
            129,
            1,
            0,
            0,
            0,
            1,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            128,
            0,
            0,
            0,
            1,
            0,
            0,
            0,
            129,
            1,
            0,
            0,
            1,
            1,
            1,
            0,
            128,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            129,
            0,
            0,
            0,
            1,
            1,
            0,
            0,
            128,
            1,
            1,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            0,
            129,
            128,
            0,
            129,
            1,
            0,
            0,
            0,
            1,
            0,
            0,
            0,
            1,
            0,
            0,
            0,
            0,
            128,
            0,
            0,
            0,
            1,
            0,
            0,
            0,
            129,
            0,
            0,
            0,
            1,
            1,
            0,
            0,
            128,
            1,
            129,
            0,
            0,
            1,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            1,
            1,
            0,
            128,
            0,
            129,
            1,
            0,
            1,
            1,
            0,
            0,
            1,
            1,
            0,
            1,
            1,
            0,
            0,
            128,
            0,
            0,
            1,
            0,
            1,
            1,
            1,
            129,
            1,
            1,
            0,
            1,
            0,
            0,
            0,
            128,
            0,
            0,
            0,
            1,
            1,
            1,
            1,
            129,
            1,
            1,
            1,
            0,
            0,
            0,
            0,
            128,
            1,
            129,
            1,
            0,
            0,
            0,
            1,
            1,
            0,
            0,
            0,
            1,
            1,
            1,
            0,
            128,
            0,
            129,
            1,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            1,
            1,
            1,
            0,
            0,
            128,
            1,
            0,
            1,
            0,
            1,
            0,
            1,
            0,
            1,
            0,
            1,
            0,
            1,
            0,
            129,
            128,
            0,
            0,
            0,
            1,
            1,
            1,
            1,
            0,
            0,
            0,
            0,
            1,
            1,
            1,
            129,
            128,
            1,
            0,
            1,
            1,
            0,
            129,
            0,
            0,
            1,
            0,
            1,
            1,
            0,
            1,
            0,
            128,
            0,
            1,
            1,
            0,
            0,
            1,
            1,
            129,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            128,
            0,
            129,
            1,
            1,
            1,
            0,
            0,
            0,
            0,
            1,
            1,
            1,
            1,
            0,
            0,
            128,
            1,
            0,
            1,
            0,
            1,
            0,
            1,
            129,
            0,
            1,
            0,
            1,
            0,
            1,
            0,
            128,
            1,
            1,
            0,
            1,
            0,
            0,
            1,
            0,
            1,
            1,
            0,
            1,
            0,
            0,
            129,
            128,
            1,
            0,
            1,
            1,
            0,
            1,
            0,
            1,
            0,
            1,
            0,
            0,
            1,
            0,
            129,
            128,
            1,
            129,
            1,
            0,
            0,
            1,
            1,
            1,
            1,
            0,
            0,
            1,
            1,
            1,
            0,
            128,
            0,
            0,
            1,
            0,
            0,
            1,
            1,
            129,
            1,
            0,
            0,
            1,
            0,
            0,
            0,
            128,
            0,
            129,
            1,
            0,
            0,
            1,
            0,
            0,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            128,
            0,
            129,
            1,
            1,
            0,
            1,
            1,
            1,
            1,
            0,
            1,
            1,
            1,
            0,
            0,
            128,
            1,
            129,
            0,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            1,
            0,
            1,
            1,
            0,
            128,
            0,
            1,
            1,
            1,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            0,
            0,
            1,
            129,
            128,
            1,
            1,
            0,
            0,
            1,
            1,
            0,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            129,
            128,
            0,
            0,
            0,
            0,
            1,
            129,
            0,
            0,
            1,
            1,
            0,
            0,
            0,
            0,
            0,
            128,
            1,
            0,
            0,
            1,
            1,
            129,
            0,
            0,
            1,
            0,
            0,
            0,
            0,
            0,
            0,
            128,
            0,
            129,
            0,
            0,
            1,
            1,
            1,
            0,
            0,
            1,
            0,
            0,
            0,
            0,
            0,
            128,
            0,
            0,
            0,
            0,
            0,
            129,
            0,
            0,
            1,
            1,
            1,
            0,
            0,
            1,
            0,
            128,
            0,
            0,
            0,
            0,
            1,
            0,
            0,
            129,
            1,
            1,
            0,
            0,
            1,
            0,
            0,
            128,
            1,
            1,
            0,
            1,
            1,
            0,
            0,
            1,
            0,
            0,
            1,
            0,
            0,
            1,
            129,
            128,
            0,
            1,
            1,
            0,
            1,
            1,
            0,
            1,
            1,
            0,
            0,
            1,
            0,
            0,
            129,
            128,
            1,
            129,
            0,
            0,
            0,
            1,
            1,
            1,
            0,
            0,
            1,
            1,
            1,
            0,
            0,
            128,
            0,
            129,
            1,
            1,
            0,
            0,
            1,
            1,
            1,
            0,
            0,
            0,
            1,
            1,
            0,
            128,
            1,
            1,
            0,
            1,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            1,
            0,
            0,
            129,
            128,
            1,
            1,
            0,
            0,
            0,
            1,
            1,
            0,
            0,
            1,
            1,
            1,
            0,
            0,
            129,
            128,
            1,
            1,
            1,
            1,
            1,
            1,
            0,
            1,
            0,
            0,
            0,
            0,
            0,
            0,
            129,
            128,
            0,
            0,
            1,
            1,
            0,
            0,
            0,
            1,
            1,
            1,
            0,
            0,
            1,
            1,
            129,
            128,
            0,
            0,
            0,
            1,
            1,
            1,
            1,
            0,
            0,
            1,
            1,
            0,
            0,
            1,
            129,
            128,
            0,
            129,
            1,
            0,
            0,
            1,
            1,
            1,
            1,
            1,
            1,
            0,
            0,
            0,
            0,
            128,
            0,
            129,
            0,
            0,
            0,
            1,
            0,
            1,
            1,
            1,
            0,
            1,
            1,
            1,
            0,
            128,
            1,
            0,
            0,
            0,
            1,
            0,
            0,
            0,
            1,
            1,
            1,
            0,
            1,
            1,
            129,
        ];

    private static ReadOnlySpan<byte> ThreeSubsets =>
        [
            128,
            0,
            1,
            129,
            0,
            0,
            1,
            1,
            0,
            2,
            2,
            1,
            2,
            2,
            2,
            130,
            128,
            0,
            0,
            129,
            0,
            0,
            1,
            1,
            130,
            2,
            1,
            1,
            2,
            2,
            2,
            1,
            128,
            0,
            0,
            0,
            2,
            0,
            0,
            1,
            130,
            2,
            1,
            1,
            2,
            2,
            1,
            129,
            128,
            2,
            2,
            130,
            0,
            0,
            2,
            2,
            0,
            0,
            1,
            1,
            0,
            1,
            1,
            129,
            128,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            129,
            1,
            2,
            2,
            1,
            1,
            2,
            130,
            128,
            0,
            1,
            129,
            0,
            0,
            1,
            1,
            0,
            0,
            2,
            2,
            0,
            0,
            2,
            130,
            128,
            0,
            2,
            130,
            0,
            0,
            2,
            2,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            129,
            128,
            0,
            1,
            1,
            0,
            0,
            1,
            1,
            130,
            2,
            1,
            1,
            2,
            2,
            1,
            129,
            128,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            129,
            1,
            1,
            1,
            2,
            2,
            2,
            130,
            128,
            0,
            0,
            0,
            1,
            1,
            1,
            1,
            129,
            1,
            1,
            1,
            2,
            2,
            2,
            130,
            128,
            0,
            0,
            0,
            1,
            1,
            129,
            1,
            2,
            2,
            2,
            2,
            2,
            2,
            2,
            130,
            128,
            0,
            1,
            2,
            0,
            0,
            129,
            2,
            0,
            0,
            1,
            2,
            0,
            0,
            1,
            130,
            128,
            1,
            1,
            2,
            0,
            1,
            129,
            2,
            0,
            1,
            1,
            2,
            0,
            1,
            1,
            130,
            128,
            1,
            2,
            2,
            0,
            129,
            2,
            2,
            0,
            1,
            2,
            2,
            0,
            1,
            2,
            130,
            128,
            0,
            1,
            129,
            0,
            1,
            1,
            2,
            1,
            1,
            2,
            2,
            1,
            2,
            2,
            130,
            128,
            0,
            1,
            129,
            2,
            0,
            0,
            1,
            130,
            2,
            0,
            0,
            2,
            2,
            2,
            0,
            128,
            0,
            0,
            129,
            0,
            0,
            1,
            1,
            0,
            1,
            1,
            2,
            1,
            1,
            2,
            130,
            128,
            1,
            1,
            129,
            0,
            0,
            1,
            1,
            130,
            0,
            0,
            1,
            2,
            2,
            0,
            0,
            128,
            0,
            0,
            0,
            1,
            1,
            2,
            2,
            129,
            1,
            2,
            2,
            1,
            1,
            2,
            130,
            128,
            0,
            2,
            130,
            0,
            0,
            2,
            2,
            0,
            0,
            2,
            2,
            1,
            1,
            1,
            129,
            128,
            1,
            1,
            129,
            0,
            1,
            1,
            1,
            0,
            2,
            2,
            2,
            0,
            2,
            2,
            130,
            128,
            0,
            0,
            129,
            0,
            0,
            0,
            1,
            130,
            2,
            2,
            1,
            2,
            2,
            2,
            1,
            128,
            0,
            0,
            0,
            0,
            0,
            129,
            1,
            0,
            1,
            2,
            2,
            0,
            1,
            2,
            130,
            128,
            0,
            0,
            0,
            1,
            1,
            0,
            0,
            130,
            2,
            129,
            0,
            2,
            2,
            1,
            0,
            128,
            1,
            2,
            130,
            0,
            129,
            2,
            2,
            0,
            0,
            1,
            1,
            0,
            0,
            0,
            0,
            128,
            0,
            1,
            2,
            0,
            0,
            1,
            2,
            129,
            1,
            2,
            2,
            2,
            2,
            2,
            130,
            128,
            1,
            1,
            0,
            1,
            2,
            130,
            1,
            129,
            2,
            2,
            1,
            0,
            1,
            1,
            0,
            128,
            0,
            0,
            0,
            0,
            1,
            129,
            0,
            1,
            2,
            130,
            1,
            1,
            2,
            2,
            1,
            128,
            0,
            2,
            2,
            1,
            1,
            0,
            2,
            129,
            1,
            0,
            2,
            0,
            0,
            2,
            130,
            128,
            1,
            1,
            0,
            0,
            129,
            1,
            0,
            2,
            0,
            0,
            2,
            2,
            2,
            2,
            130,
            128,
            0,
            1,
            1,
            0,
            1,
            2,
            2,
            0,
            1,
            130,
            2,
            0,
            0,
            1,
            129,
            128,
            0,
            0,
            0,
            2,
            0,
            0,
            0,
            130,
            2,
            1,
            1,
            2,
            2,
            2,
            129,
            128,
            0,
            0,
            0,
            0,
            0,
            0,
            2,
            129,
            1,
            2,
            2,
            1,
            2,
            2,
            130,
            128,
            2,
            2,
            130,
            0,
            0,
            2,
            2,
            0,
            0,
            1,
            2,
            0,
            0,
            1,
            129,
            128,
            0,
            1,
            129,
            0,
            0,
            1,
            2,
            0,
            0,
            2,
            2,
            0,
            2,
            2,
            130,
            128,
            1,
            2,
            0,
            0,
            129,
            2,
            0,
            0,
            1,
            130,
            0,
            0,
            1,
            2,
            0,
            128,
            0,
            0,
            0,
            1,
            1,
            129,
            1,
            2,
            2,
            130,
            2,
            0,
            0,
            0,
            0,
            128,
            1,
            2,
            0,
            1,
            2,
            0,
            1,
            130,
            0,
            129,
            2,
            0,
            1,
            2,
            0,
            128,
            1,
            2,
            0,
            2,
            0,
            1,
            2,
            129,
            130,
            0,
            1,
            0,
            1,
            2,
            0,
            128,
            0,
            1,
            1,
            2,
            2,
            0,
            0,
            1,
            1,
            130,
            2,
            0,
            0,
            1,
            129,
            128,
            0,
            1,
            1,
            1,
            1,
            130,
            2,
            2,
            2,
            0,
            0,
            0,
            0,
            1,
            129,
            128,
            1,
            0,
            129,
            0,
            1,
            0,
            1,
            2,
            2,
            2,
            2,
            2,
            2,
            2,
            130,
            128,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            130,
            1,
            2,
            1,
            2,
            1,
            2,
            129,
            128,
            0,
            2,
            2,
            1,
            129,
            2,
            2,
            0,
            0,
            2,
            2,
            1,
            1,
            2,
            130,
            128,
            0,
            2,
            130,
            0,
            0,
            1,
            1,
            0,
            0,
            2,
            2,
            0,
            0,
            1,
            129,
            128,
            2,
            2,
            0,
            1,
            2,
            130,
            1,
            0,
            2,
            2,
            0,
            1,
            2,
            2,
            129,
            128,
            1,
            0,
            1,
            2,
            2,
            130,
            2,
            2,
            2,
            2,
            2,
            0,
            1,
            0,
            129,
            128,
            0,
            0,
            0,
            2,
            1,
            2,
            1,
            130,
            1,
            2,
            1,
            2,
            1,
            2,
            129,
            128,
            1,
            0,
            129,
            0,
            1,
            0,
            1,
            0,
            1,
            0,
            1,
            2,
            2,
            2,
            130,
            128,
            2,
            2,
            130,
            0,
            1,
            1,
            1,
            0,
            2,
            2,
            2,
            0,
            1,
            1,
            129,
            128,
            0,
            0,
            2,
            1,
            129,
            1,
            2,
            0,
            0,
            0,
            2,
            1,
            1,
            1,
            130,
            128,
            0,
            0,
            0,
            2,
            129,
            1,
            2,
            2,
            1,
            1,
            2,
            2,
            1,
            1,
            130,
            128,
            2,
            2,
            2,
            0,
            129,
            1,
            1,
            0,
            1,
            1,
            1,
            0,
            2,
            2,
            130,
            128,
            0,
            0,
            2,
            1,
            1,
            1,
            2,
            129,
            1,
            1,
            2,
            0,
            0,
            0,
            130,
            128,
            1,
            1,
            0,
            0,
            129,
            1,
            0,
            0,
            1,
            1,
            0,
            2,
            2,
            2,
            130,
            128,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            2,
            1,
            129,
            2,
            2,
            1,
            1,
            130,
            128,
            1,
            1,
            0,
            0,
            129,
            1,
            0,
            2,
            2,
            2,
            2,
            2,
            2,
            2,
            130,
            128,
            0,
            2,
            2,
            0,
            0,
            1,
            1,
            0,
            0,
            129,
            1,
            0,
            0,
            2,
            130,
            128,
            0,
            2,
            2,
            1,
            1,
            2,
            2,
            129,
            1,
            2,
            2,
            0,
            0,
            2,
            130,
            128,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            2,
            129,
            1,
            130,
            128,
            0,
            0,
            130,
            0,
            0,
            0,
            1,
            0,
            0,
            0,
            2,
            0,
            0,
            0,
            129,
            128,
            2,
            2,
            2,
            1,
            2,
            2,
            2,
            0,
            2,
            2,
            2,
            129,
            2,
            2,
            130,
            128,
            1,
            0,
            129,
            2,
            2,
            2,
            2,
            2,
            2,
            2,
            2,
            2,
            2,
            2,
            130,
            128,
            1,
            1,
            129,
            2,
            0,
            1,
            1,
            130,
            2,
            0,
            1,
            2,
            2,
            2,
            0,
        ];

    private static int Interpolate(int a, int b, ReadOnlySpan<byte> weights, int index) =>
        ((a * (64 - weights[index])) + (b * weights[index]) + 32) >> 6;

    // One BC7 block into 4x4 RGBA pixels, 4 bytes each. A reserved mode decodes as transparent black.
    public static void DecodeBc7(ReadOnlySpan<byte> block, Span<byte> target, int pitch)
    {
        var bits = new BitReader(block);
        int mode = 0;
        while (mode < 8 && bits.Read(1) == 0)
            mode++;
        if (mode >= 8)
        {
            for (int y = 0; y < 4; y++)
                target.Slice(y * pitch, 16).Clear();
            return;
        }

        int partition = 0;
        int subsets = 1;
        int rotation = 0;
        int indexSelection = 0;
        if (mode is 0 or 1 or 2 or 3 or 7)
        {
            subsets = mode is 0 or 2 ? 3 : 2;
            partition = bits.Read(mode == 0 ? 4 : 6);
        }
        int endpointCount = subsets * 2;
        if (mode is 4 or 5)
        {
            rotation = bits.Read(2);
            if (mode == 4)
                indexSelection = bits.Read(1);
        }

        Span<int> endpoints = stackalloc int[6 * 4];
        for (int c = 0; c < 3; c++)
        {
            for (int e = 0; e < endpointCount; e++)
                endpoints[(e * 4) + c] = bits.Read(Bc7ColourBits[mode]);
        }
        if (Bc7AlphaBits[mode] > 0)
        {
            for (int e = 0; e < endpointCount; e++)
                endpoints[(e * 4) + 3] = bits.Read(Bc7AlphaBits[mode]);
        }

        if (mode is 0 or 1 or 3 or 6 or 7)
        {
            for (int e = 0; e < endpointCount; e++)
            {
                for (int c = 0; c < 4; c++)
                    endpoints[(e * 4) + c] <<= 1;
            }
            if (mode == 1)
            {
                int p0 = bits.Read(1);
                int p1 = bits.Read(1);
                for (int c = 0; c < 3; c++)
                {
                    endpoints[c] |= p0;
                    endpoints[4 + c] |= p0;
                    endpoints[8 + c] |= p1;
                    endpoints[12 + c] |= p1;
                }
            }
            else
            {
                for (int e = 0; e < endpointCount; e++)
                {
                    int p = bits.Read(1);
                    for (int c = 0; c < 4; c++)
                        endpoints[(e * 4) + c] |= p;
                }
            }
        }

        int pBit = (Bc7ModesWithPBits >> mode) & 1;
        for (int e = 0; e < endpointCount; e++)
        {
            int colourBits = Bc7ColourBits[mode] + pBit;
            for (int c = 0; c < 3; c++)
            {
                int v = endpoints[(e * 4) + c] << (8 - colourBits);
                endpoints[(e * 4) + c] = v | (v >> colourBits);
            }
            int alphaBits = Bc7AlphaBits[mode] + pBit;
            int a = endpoints[(e * 4) + 3] << (8 - alphaBits);
            endpoints[(e * 4) + 3] = a | (a >> alphaBits);
        }
        if (Bc7AlphaBits[mode] == 0)
        {
            for (int e = 0; e < endpointCount; e++)
                endpoints[(e * 4) + 3] = 0xFF;
        }

        int indexBits =
            mode is 0 or 1 ? 3
            : mode == 6 ? 4
            : 2;
        int indexBits2 =
            mode == 4 ? 3
            : mode == 5 ? 2
            : 0;
        ReadOnlySpan<byte> weights =
            indexBits == 2 ? Weights2
            : indexBits == 3 ? Weights3
            : Weights4;
        ReadOnlySpan<byte> weights2 = indexBits2 == 2 ? Weights2 : Weights3;
        ReadOnlySpan<byte> table =
            subsets == 1 ? default
            : subsets == 2 ? TwoSubsets
            : ThreeSubsets;

        Span<int> indices = stackalloc int[16];
        for (int p = 0; p < 16; p++)
        {
            int set = subsets == 1 ? (p == 0 ? 0x80 : 0) : table[(partition * 16) + p];
            indices[p] = bits.Read((set & 0x80) != 0 ? indexBits - 1 : indexBits);
        }

        for (int p = 0; p < 16; p++)
        {
            int set = subsets == 1 ? 0 : table[(partition * 16) + p] & 0x03;
            int e0 = set * 2 * 4;
            int e1 = e0 + 4;
            int index = indices[p];
            int r;
            int g;
            int b;
            int a;
            if (indexBits2 == 0)
            {
                r = Interpolate(endpoints[e0], endpoints[e1], weights, index);
                g = Interpolate(endpoints[e0 + 1], endpoints[e1 + 1], weights, index);
                b = Interpolate(endpoints[e0 + 2], endpoints[e1 + 2], weights, index);
                a = Interpolate(endpoints[e0 + 3], endpoints[e1 + 3], weights, index);
            }
            else
            {
                int index2 = bits.Read(p == 0 ? indexBits2 - 1 : indexBits2);
                if (indexSelection == 0)
                {
                    r = Interpolate(endpoints[e0], endpoints[e1], weights, index);
                    g = Interpolate(endpoints[e0 + 1], endpoints[e1 + 1], weights, index);
                    b = Interpolate(endpoints[e0 + 2], endpoints[e1 + 2], weights, index);
                    a = Interpolate(endpoints[e0 + 3], endpoints[e1 + 3], weights2, index2);
                }
                else
                {
                    r = Interpolate(endpoints[e0], endpoints[e1], weights2, index2);
                    g = Interpolate(endpoints[e0 + 1], endpoints[e1 + 1], weights2, index2);
                    b = Interpolate(endpoints[e0 + 2], endpoints[e1 + 2], weights2, index2);
                    a = Interpolate(endpoints[e0 + 3], endpoints[e1 + 3], weights, index);
                }
            }
            switch (rotation)
            {
                case 1:
                    (a, r) = (r, a);
                    break;
                case 2:
                    (a, g) = (g, a);
                    break;
                case 3:
                    (a, b) = (b, a);
                    break;
            }
            Span<byte> pixel = target.Slice(((p >> 2) * pitch) + ((p & 3) * 4), 4);
            pixel[0] = (byte)r;
            pixel[1] = (byte)g;
            pixel[2] = (byte)b;
            pixel[3] = (byte)a;
        }
    }

    // One BC6H block into 4x4 RGBA half-float pixels, 8 bytes each, alpha 1. A reserved mode decodes as black.
    public static void DecodeBc6h(ReadOnlySpan<byte> block, Span<byte> target, int pitch, bool signed)
    {
        var bits = new BitReader(block);
        Span<int> r = stackalloc int[4];
        Span<int> g = stackalloc int[4];
        Span<int> b = stackalloc int[4];
        int mode = bits.Read(2);
        if (mode > 1)
            mode |= bits.Read(3) << 2;
        int partition = 0;

        switch (mode)
        {
            case 0b00:
                {
                    g[2] |= bits.Read(1) << 4;
                    b[2] |= bits.Read(1) << 4;
                    b[3] |= bits.Read(1) << 4;
                    r[0] |= bits.Read(10);
                    g[0] |= bits.Read(10);
                    b[0] |= bits.Read(10);
                    r[1] |= bits.Read(5);
                    g[3] |= bits.Read(1) << 4;
                    g[2] |= bits.Read(4);
                    g[1] |= bits.Read(5);
                    b[3] |= bits.Read(1);
                    g[3] |= bits.Read(4);
                    b[1] |= bits.Read(5);
                    b[3] |= bits.Read(1) << 1;
                    b[2] |= bits.Read(4);
                    r[2] |= bits.Read(5);
                    b[3] |= bits.Read(1) << 2;
                    r[3] |= bits.Read(5);
                    b[3] |= bits.Read(1) << 3;
                    partition = bits.Read(5);
                    mode = 0;
                }
                break;
            case 0b01:
                {
                    g[2] |= bits.Read(1) << 5;
                    g[3] |= bits.Read(1) << 4;
                    g[3] |= bits.Read(1) << 5;
                    r[0] |= bits.Read(7);
                    b[3] |= bits.Read(1);
                    b[3] |= bits.Read(1) << 1;
                    b[2] |= bits.Read(1) << 4;
                    g[0] |= bits.Read(7);
                    b[2] |= bits.Read(1) << 5;
                    b[3] |= bits.Read(1) << 2;
                    g[2] |= bits.Read(1) << 4;
                    b[0] |= bits.Read(7);
                    b[3] |= bits.Read(1) << 3;
                    b[3] |= bits.Read(1) << 5;
                    b[3] |= bits.Read(1) << 4;
                    r[1] |= bits.Read(6);
                    g[2] |= bits.Read(4);
                    g[1] |= bits.Read(6);
                    g[3] |= bits.Read(4);
                    b[1] |= bits.Read(6);
                    b[2] |= bits.Read(4);
                    r[2] |= bits.Read(6);
                    r[3] |= bits.Read(6);
                    partition = bits.Read(5);
                    mode = 1;
                }
                break;
            case 0b00010:
                {
                    r[0] |= bits.Read(10);
                    g[0] |= bits.Read(10);
                    b[0] |= bits.Read(10);
                    r[1] |= bits.Read(5);
                    r[0] |= bits.Read(1) << 10;
                    g[2] |= bits.Read(4);
                    g[1] |= bits.Read(4);
                    g[0] |= bits.Read(1) << 10;
                    b[3] |= bits.Read(1);
                    g[3] |= bits.Read(4);
                    b[1] |= bits.Read(4);
                    b[0] |= bits.Read(1) << 10;
                    b[3] |= bits.Read(1) << 1;
                    b[2] |= bits.Read(4);
                    r[2] |= bits.Read(5);
                    b[3] |= bits.Read(1) << 2;
                    r[3] |= bits.Read(5);
                    b[3] |= bits.Read(1) << 3;
                    partition = bits.Read(5);
                    mode = 2;
                }
                break;
            case 0b00110:
                {
                    r[0] |= bits.Read(10);
                    g[0] |= bits.Read(10);
                    b[0] |= bits.Read(10);
                    r[1] |= bits.Read(4);
                    r[0] |= bits.Read(1) << 10;
                    g[3] |= bits.Read(1) << 4;
                    g[2] |= bits.Read(4);
                    g[1] |= bits.Read(5);
                    g[0] |= bits.Read(1) << 10;
                    g[3] |= bits.Read(4);
                    b[1] |= bits.Read(4);
                    b[0] |= bits.Read(1) << 10;
                    b[3] |= bits.Read(1) << 1;
                    b[2] |= bits.Read(4);
                    r[2] |= bits.Read(4);
                    b[3] |= bits.Read(1);
                    b[3] |= bits.Read(1) << 2;
                    r[3] |= bits.Read(4);
                    g[2] |= bits.Read(1) << 4;
                    b[3] |= bits.Read(1) << 3;
                    partition = bits.Read(5);
                    mode = 3;
                }
                break;
            case 0b01010:
                {
                    r[0] |= bits.Read(10);
                    g[0] |= bits.Read(10);
                    b[0] |= bits.Read(10);
                    r[1] |= bits.Read(4);
                    r[0] |= bits.Read(1) << 10;
                    b[2] |= bits.Read(1) << 4;
                    g[2] |= bits.Read(4);
                    g[1] |= bits.Read(4);
                    g[0] |= bits.Read(1) << 10;
                    b[3] |= bits.Read(1);
                    g[3] |= bits.Read(4);
                    b[1] |= bits.Read(5);
                    b[0] |= bits.Read(1) << 10;
                    b[2] |= bits.Read(4);
                    r[2] |= bits.Read(4);
                    b[3] |= bits.Read(1) << 1;
                    b[3] |= bits.Read(1) << 2;
                    r[3] |= bits.Read(4);
                    b[3] |= bits.Read(1) << 4;
                    b[3] |= bits.Read(1) << 3;
                    partition = bits.Read(5);
                    mode = 4;
                }
                break;
            case 0b01110:
                {
                    r[0] |= bits.Read(9);
                    b[2] |= bits.Read(1) << 4;
                    g[0] |= bits.Read(9);
                    g[2] |= bits.Read(1) << 4;
                    b[0] |= bits.Read(9);
                    b[3] |= bits.Read(1) << 4;
                    r[1] |= bits.Read(5);
                    g[3] |= bits.Read(1) << 4;
                    g[2] |= bits.Read(4);
                    g[1] |= bits.Read(5);
                    b[3] |= bits.Read(1);
                    g[3] |= bits.Read(4);
                    b[1] |= bits.Read(5);
                    b[3] |= bits.Read(1) << 1;
                    b[2] |= bits.Read(4);
                    r[2] |= bits.Read(5);
                    b[3] |= bits.Read(1) << 2;
                    r[3] |= bits.Read(5);
                    b[3] |= bits.Read(1) << 3;
                    partition = bits.Read(5);
                    mode = 5;
                }
                break;
            case 0b10010:
                {
                    r[0] |= bits.Read(8);
                    g[3] |= bits.Read(1) << 4;
                    b[2] |= bits.Read(1) << 4;
                    g[0] |= bits.Read(8);
                    b[3] |= bits.Read(1) << 2;
                    g[2] |= bits.Read(1) << 4;
                    b[0] |= bits.Read(8);
                    b[3] |= bits.Read(1) << 3;
                    b[3] |= bits.Read(1) << 4;
                    r[1] |= bits.Read(6);
                    g[2] |= bits.Read(4);
                    g[1] |= bits.Read(5);
                    b[3] |= bits.Read(1);
                    g[3] |= bits.Read(4);
                    b[1] |= bits.Read(5);
                    b[3] |= bits.Read(1) << 1;
                    b[2] |= bits.Read(4);
                    r[2] |= bits.Read(6);
                    r[3] |= bits.Read(6);
                    partition = bits.Read(5);
                    mode = 6;
                }
                break;
            case 0b10110:
                {
                    r[0] |= bits.Read(8);
                    b[3] |= bits.Read(1);
                    b[2] |= bits.Read(1) << 4;
                    g[0] |= bits.Read(8);
                    g[2] |= bits.Read(1) << 5;
                    g[2] |= bits.Read(1) << 4;
                    b[0] |= bits.Read(8);
                    g[3] |= bits.Read(1) << 5;
                    b[3] |= bits.Read(1) << 4;
                    r[1] |= bits.Read(5);
                    g[3] |= bits.Read(1) << 4;
                    g[2] |= bits.Read(4);
                    g[1] |= bits.Read(6);
                    g[3] |= bits.Read(4);
                    b[1] |= bits.Read(5);
                    b[3] |= bits.Read(1) << 1;
                    b[2] |= bits.Read(4);
                    r[2] |= bits.Read(5);
                    b[3] |= bits.Read(1) << 2;
                    r[3] |= bits.Read(5);
                    b[3] |= bits.Read(1) << 3;
                    partition = bits.Read(5);
                    mode = 7;
                }
                break;
            case 0b11010:
                {
                    r[0] |= bits.Read(8);
                    b[3] |= bits.Read(1) << 1;
                    b[2] |= bits.Read(1) << 4;
                    g[0] |= bits.Read(8);
                    b[2] |= bits.Read(1) << 5;
                    g[2] |= bits.Read(1) << 4;
                    b[0] |= bits.Read(8);
                    b[3] |= bits.Read(1) << 5;
                    b[3] |= bits.Read(1) << 4;
                    r[1] |= bits.Read(5);
                    g[3] |= bits.Read(1) << 4;
                    g[2] |= bits.Read(4);
                    g[1] |= bits.Read(5);
                    b[3] |= bits.Read(1);
                    g[3] |= bits.Read(4);
                    b[1] |= bits.Read(6);
                    b[2] |= bits.Read(4);
                    r[2] |= bits.Read(5);
                    b[3] |= bits.Read(1) << 2;
                    r[3] |= bits.Read(5);
                    b[3] |= bits.Read(1) << 3;
                    partition = bits.Read(5);
                    mode = 8;
                }
                break;
            case 0b11110:
                {
                    r[0] |= bits.Read(6);
                    g[3] |= bits.Read(1) << 4;
                    b[3] |= bits.Read(1);
                    b[3] |= bits.Read(1) << 1;
                    b[2] |= bits.Read(1) << 4;
                    g[0] |= bits.Read(6);
                    g[2] |= bits.Read(1) << 5;
                    b[2] |= bits.Read(1) << 5;
                    b[3] |= bits.Read(1) << 2;
                    g[2] |= bits.Read(1) << 4;
                    b[0] |= bits.Read(6);
                    g[3] |= bits.Read(1) << 5;
                    b[3] |= bits.Read(1) << 3;
                    b[3] |= bits.Read(1) << 5;
                    b[3] |= bits.Read(1) << 4;
                    r[1] |= bits.Read(6);
                    g[2] |= bits.Read(4);
                    g[1] |= bits.Read(6);
                    g[3] |= bits.Read(4);
                    b[1] |= bits.Read(6);
                    b[2] |= bits.Read(4);
                    r[2] |= bits.Read(6);
                    r[3] |= bits.Read(6);
                    partition = bits.Read(5);
                    mode = 9;
                }
                break;
            case 0b00011:
                {
                    r[0] |= bits.Read(10);
                    g[0] |= bits.Read(10);
                    b[0] |= bits.Read(10);
                    r[1] |= bits.Read(10);
                    g[1] |= bits.Read(10);
                    b[1] |= bits.Read(10);
                    mode = 10;
                }
                break;
            case 0b00111:
                {
                    r[0] |= bits.Read(10);
                    g[0] |= bits.Read(10);
                    b[0] |= bits.Read(10);
                    r[1] |= bits.Read(9);
                    r[0] |= bits.Read(1) << 10;
                    g[1] |= bits.Read(9);
                    g[0] |= bits.Read(1) << 10;
                    b[1] |= bits.Read(9);
                    b[0] |= bits.Read(1) << 10;
                    mode = 11;
                }
                break;
            case 0b01011:
                {
                    r[0] |= bits.Read(10);
                    g[0] |= bits.Read(10);
                    b[0] |= bits.Read(10);
                    r[1] |= bits.Read(8);
                    r[0] |= bits.ReadReversed(2) << 10;
                    g[1] |= bits.Read(8);
                    g[0] |= bits.ReadReversed(2) << 10;
                    b[1] |= bits.Read(8);
                    b[0] |= bits.ReadReversed(2) << 10;
                    mode = 12;
                }
                break;
            case 0b01111:
                {
                    r[0] |= bits.Read(10);
                    g[0] |= bits.Read(10);
                    b[0] |= bits.Read(10);
                    r[1] |= bits.Read(4);
                    r[0] |= bits.ReadReversed(6) << 10;
                    g[1] |= bits.Read(4);
                    g[0] |= bits.ReadReversed(6) << 10;
                    b[1] |= bits.Read(4);
                    b[0] |= bits.ReadReversed(6) << 10;
                    mode = 13;
                }
                break;
            default:
                for (int p = 0; p < 16; p++)
                    WriteHalves(target, pitch, p, 0, 0, 0);
                return;
        }

        int subsets = mode >= 10 ? 0 : 1;
        int baseBits = Bc6BaseBits[mode];
        if (signed)
        {
            r[0] = ExtendSign(r[0], baseBits);
            g[0] = ExtendSign(g[0], baseBits);
            b[0] = ExtendSign(b[0], baseBits);
        }
        int endpointCount = (subsets + 1) * 2;
        if ((mode != 9 && mode != 10) || signed)
        {
            for (int i = 1; i < endpointCount; i++)
            {
                r[i] = ExtendSign(r[i], Bc6RedBits[mode]);
                g[i] = ExtendSign(g[i], Bc6GreenBits[mode]);
                b[i] = ExtendSign(b[i], Bc6BlueBits[mode]);
            }
        }
        if (mode != 9 && mode != 10)
        {
            for (int i = 1; i < endpointCount; i++)
            {
                r[i] = TransformInverse(r[i], r[0], baseBits, signed);
                g[i] = TransformInverse(g[i], g[0], baseBits, signed);
                b[i] = TransformInverse(b[i], b[0], baseBits, signed);
            }
        }
        for (int i = 0; i < endpointCount; i++)
        {
            r[i] = Unquantize(r[i], baseBits, signed);
            g[i] = Unquantize(g[i], baseBits, signed);
            b[i] = Unquantize(b[i], baseBits, signed);
        }

        ReadOnlySpan<byte> weights = mode >= 10 ? Weights4 : Weights3;
        for (int p = 0; p < 16; p++)
        {
            int set = mode >= 10 ? (p == 0 ? 0x80 : 0) : TwoSubsets[(partition * 16) + p];
            int indexBits = mode >= 10 ? 4 : 3;
            if ((set & 0x80) != 0)
                indexBits--;
            int index = bits.Read(indexBits);
            int e = (set & 0x01) * 2;
            WriteHalves(
                target,
                pitch,
                p,
                FinishUnquantize(Interpolate(r[e], r[e + 1], weights, index), signed),
                FinishUnquantize(Interpolate(g[e], g[e + 1], weights, index), signed),
                FinishUnquantize(Interpolate(b[e], b[e + 1], weights, index), signed)
            );
        }
    }

    private static void WriteHalves(Span<byte> target, int pitch, int p, ushort r, ushort g, ushort b)
    {
        Span<byte> pixel = target.Slice(((p >> 2) * pitch) + ((p & 3) * 8), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(pixel, r);
        BinaryPrimitives.WriteUInt16LittleEndian(pixel[2..], g);
        BinaryPrimitives.WriteUInt16LittleEndian(pixel[4..], b);
        BinaryPrimitives.WriteUInt16LittleEndian(pixel[6..], 0x3C00);
    }

    private static int ExtendSign(int value, int bits) => (value << (32 - bits)) >> (32 - bits);

    private static int TransformInverse(int value, int a0, int bits, bool signed)
    {
        value = (value + a0) & ((1 << bits) - 1);
        return signed ? ExtendSign(value, bits) : value;
    }

    private static int Unquantize(int value, int bits, bool signed)
    {
        if (!signed)
        {
            if (bits >= 15)
                return value;
            if (value == 0)
                return 0;
            if (value == (1 << bits) - 1)
                return 0xFFFF;
            return ((value << 16) + 0x8000) >> bits;
        }
        if (bits >= 16)
            return value;
        bool negative = value < 0;
        if (negative)
            value = -value;
        int unquantized;
        if (value == 0)
            unquantized = 0;
        else if (value >= (1 << (bits - 1)) - 1)
            unquantized = 0x7FFF;
        else
            unquantized = ((value << 15) + 0x4000) >> (bits - 1);
        return negative ? -unquantized : unquantized;
    }

    private static ushort FinishUnquantize(int value, bool signed)
    {
        if (!signed)
            return (ushort)((value * 31) >> 6);
        value = value < 0 ? -(((-value) * 31) >> 5) : (value * 31) >> 5;
        return value < 0 ? (ushort)(0x8000 | -value) : (ushort)value;
    }

    // Reads a 128-bit block from its least significant bit up.
    private ref struct BitReader(ReadOnlySpan<byte> block)
    {
        private ulong _low = BinaryPrimitives.ReadUInt64LittleEndian(block);
        private ulong _high = BinaryPrimitives.ReadUInt64LittleEndian(block[8..]);

        public int Read(int count)
        {
            if (count == 0)
                return 0;
            ulong mask = (1UL << count) - 1;
            int value = (int)(_low & mask);
            _low = (_low >> count) | ((_high & mask) << (64 - count));
            _high >>= count;
            return value;
        }

        // BC6H stores a few endpoint fields with their bits in reverse order.
        public int ReadReversed(int count)
        {
            int value = Read(count);
            int result = 0;
            for (int i = 0; i < count; i++)
            {
                result = (result << 1) | (value & 1);
                value >>= 1;
            }
            return result;
        }
    }
}
