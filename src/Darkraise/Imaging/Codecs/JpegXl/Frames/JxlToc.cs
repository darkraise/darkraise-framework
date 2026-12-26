// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/toc.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.Frames;

// A frame's table of contents: section sizes in stream order, and for each the section it holds (its id). Total is the
// bytes from the byte boundary after the TOC to the frame's end.
internal sealed record JxlToc(uint[] Sizes, int[] Ids, long Total)
{
    public const int MaxEntries = 65536;

    private static readonly JxlU32 Size0 = JxlU32.BitsOffset(10, 0);
    private static readonly JxlU32 Size1 = JxlU32.BitsOffset(14, 1024);
    private static readonly JxlU32 Size2 = JxlU32.BitsOffset(22, 17408);
    private static readonly JxlU32 Size3 = JxlU32.BitsOffset(30, 4211712);

    // NumTocEntries (toc.h): one section for a single group and pass, else the LF global, the LF groups, the HF global
    // and one per group and pass.
    public static long Entries(JxlFrameDimensions dimensions, int passes) =>
        dimensions.NumGroups == 1 && passes == 1 ? 1 : 2 + dimensions.NumDcGroups + (dimensions.NumGroups * passes);

    // The permutation's histograms are charged to budget.
    public static JxlToc Read(JxlBitReader reader, long entries, JxlDecodeBudget budget)
    {
        ArgumentNullException.ThrowIfNull(reader);
        if (entries > MaxEntries)
        {
            throw new MalformedFileException($"A JPEG XL frame has {entries} sections, more than {MaxEntries}.");
        }

        if (reader.Position >= reader.Length)
        {
            throw NotEnoughBytes();
        }

        int count = (int)entries;
        int[]? permutation = null;
        if (reader.ReadBool())
        {
            CheckBudget(reader, count);
            permutation = JxlPermutation.Decode(reader, 0, count, bytes => budget.Charge(bytes, "TOC permutation histograms"));
        }

        reader.JumpToByteBoundary();
        CheckBudget(reader, count);
        uint[] sizes = new uint[count];
        long total = 0;
        for (int i = 0; i < count; i++)
        {
            sizes[i] = reader.ReadU32(Size0, Size1, Size2, Size3);
            total += sizes[i];
        }

        reader.JumpToByteBoundary();
        CheckBudget(reader, 0);
        int[] ids = new int[count];
        for (int i = 0; i < count; i++)
        {
            ids[permutation is null ? i : permutation[i]] = i;
        }

        return new JxlToc(sizes, ids, total);
    }

    // Every entry costs at least 12 bits, so a TOC larger than the bytes left is refused before it is read.
    private static void CheckBudget(JxlBitReader reader, long entries)
    {
        long budget = reader.Length;
        long spent = reader.Position;
        if (spent > budget || entries * 12 > budget - spent)
        {
            throw NotEnoughBytes();
        }
    }

    private static MalformedFileException NotEnoughBytes() =>
        new("A JPEG XL frame's table of contents runs past the codestream's end.");
}
