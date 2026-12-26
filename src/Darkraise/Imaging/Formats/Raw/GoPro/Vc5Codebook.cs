// Origin: https://github.com/gopro/gpr (source/lib/vc5_decoder/vlc.c, codebooks.c; vc5_common/table17.inc)
// Version: commit 446c736a38fb14f51343605c0780d347dc602f89, ported to C#.
// Licence: MIT, Copyright 2018 GoPro, Inc. (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Imaging.Formats.Raw.GoPro;

/// <summary>
/// Codebook 17, the only one of the baseline codec: codes of 1 to 26 bits for magnitudes, runs of zeros and the end of a band.
/// </summary>
internal sealed class Vc5Codebook
{
    /// <summary>The symbol that ends a band.</summary>
    public const int End = short.MinValue;

    // Every number of so many bits starts a code or is the start of longer ones, which a table of their own tells apart.
    private const int FirstBits = 13;
    private const int LongestBits = 26;
    private const int LongestRun = 320;

    // In the first table: the first of the tables of longer codes; the others follow it.
    private const short Longer = short.MinValue + 1;

    private readonly Table _first;
    private readonly Table[] _longer;

    private Vc5Codebook()
    {
        ReadOnlySpan<byte> lengths = CodeLengths;
        ReadOnlySpan<short> symbols = CodeSymbols;
        var firstLengths = new List<byte>();
        var firstSymbols = new List<short>();
        var longer = new List<Table>();
        for (int i = 0; i < lengths.Length; )
        {
            if (lengths[i] <= FirstBits)
            {
                firstLengths.Add(lengths[i]);
                firstSymbols.Add(symbols[i++]);
                continue;
            }

            // The codes with one start are together because the lists are in the order of the codes.
            var restLengths = new List<byte>();
            int start = i;
            for (int filled = 0; filled < 1 << (LongestBits - FirstBits); i++)
            {
                filled += 1 << (LongestBits - lengths[i]);
                restLengths.Add((byte)(lengths[i] - FirstBits));
            }

            longer.Add(new Table(restLengths, symbols[start..i].ToArray()));
            firstLengths.Add(FirstBits);
            firstSymbols.Add((short)(Longer + longer.Count - 1));
        }

        _first = new Table(firstLengths, [.. firstSymbols]);
        _longer = [.. longer];
    }

    public static Vc5Codebook Instance { get; } = new();

    // The codes' lengths in the order of the codes, which gives the codes themselves: no number of 26 bits is without one.
    // csharpier-ignore
    private static ReadOnlySpan<byte> CodeLengths =>
    [
        1, 2, 6, 10, 12, 15, 17, 19, 20, 21, 24, 25, 25, 23, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25,
        25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25,
        25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25,
        25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 26, 26, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25,
        25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25, 25,
        25, 25, 25, 25, 25, 16, 14, 13, 11, 9, 9, 10, 12, 15, 18, 19, 22, 25, 25, 24, 23, 21, 20, 17, 16, 14, 13, 12, 15,
        18, 19, 20, 21, 21, 17, 16, 14, 13, 7, 5, 9, 11, 11, 10, 8, 7, 8, 10, 13, 15, 18, 19, 20, 22, 22, 24, 24, 23, 23,
        23, 17, 18, 19, 20, 21, 22, 22, 17, 14, 12, 11, 9, 7, 6, 8, 13, 16, 18, 19, 20, 21, 21, 17, 15, 16, 18, 19, 20, 24,
        24, 23, 22, 21, 18, 19, 20, 23, 24, 24, 22, 21, 15, 12, 13, 13, 12, 10, 11, 14, 16, 17, 17, 15, 13, 12, 10, 7, 3,
    ];

    // What each code stands for: a magnitude, 0 for one zero, or a run of zeros as its negative length.
    // csharpier-ignore
    private static ReadOnlySpan<short> CodeSymbols =>
    [
        0, 1, 4, 14, 23, 41, 54, 69, 77, 85, 108, 237, 238, 101, 172, 173, 170, 171, 227, 162, 156, 157, 243, 134, 135, 136,
        128, 129, 247, 127, 178, 179, 214, 118, 204, 205, 198, 199, 245, 246, 242, 244, 230, 119, 193, 194, 186, 187, 211,
        190, 163, 164, 220, 221, 216, 217, 212, 213, 206, 208, 209, 210, 122, 248, 235, 148, 253, 254, 123, 124, 215, 117,
        234, 236, 142, 143, 153, 154, 176, 177, 174, 175, 184, 185, 240, 241, 239, 141, 139, 140, 125, 126, 130, 131, 228,
        229, 232, 233, 132, 133, 137, 138, 255, 116, End, 249, 250, 251, 252, 120, 121, 222, 224, 218, 219, 200, 201, 191,
        192, 149, 150, 151, 152, 146, 147, 144, 145, 165, 166, 167, 168, 158, 159, 223, 169, 207, 197, 202, 203, 188, 189,
        225, 226, 195, 196, 182, 183, 231, 155, 160, 161, 48, 36, 30, 19, 11, -32, 15, 24, 42, 62, 70, 94, 180, 181, 109,
        102, 86, 78, 55, 49, 37, 31, 25, 43, 63, 71, 79, 87, 88, 56, 50, 38, -180, 6, 3, 12, 20, -100, -60, -20, -12, 9, 16,
        32, 44, 64, 72, 80, 95, 96, 110, 111, 103, 104, 105, 57, 65, 73, 81, 89, 97, 98, 58, 39, 26, 21, 13, 7, 5, 10, 33,
        51, 66, 74, 82, 90, 91, 59, 45, 52, 67, 75, 83, 112, 113, 106, 99, 92, 68, 76, 84, 107, 114, 115, 100, 93, 46, 27,
        34, -320, 28, 17, 22, 40, 53, 60, 61, 47, 35, 29, 18, 8, 2,
    ];

    /// <summary>
    /// The next symbol: a magnitude, whose sign bit follows, 0 for one zero, less than 0 for a run of so many zeros, or
    /// <see cref="End"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Next(RawBitReader reader)
    {
        int symbol = _first.Symbols[reader.Symbol(_first.Codes)];
        return symbol < -LongestRun ? NextLonger(reader, symbol) : symbol;
    }

    private int NextLonger(RawBitReader reader, int symbol)
    {
        Table table = _longer[symbol - Longer];
        return table.Symbols[reader.Symbol(table.Codes)];
    }

    private sealed class Table(List<byte> lengths, short[] symbols)
    {
        public RawHuffmanTable Codes { get; } =
            RawHuffmanTable.FromLengths([.. lengths], [.. Enumerable.Range(0, lengths.Count).Select(index => (byte)index)]);

        public short[] Symbols { get; } = symbols;
    }
}
