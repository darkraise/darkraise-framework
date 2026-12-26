// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibDecoder/TDecSbac.cpp, source/Lib/TLibCommon/TComRom.cpp, source/Lib/TLibCommon/TComChromaFormat.h
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;

// The binarizations of 9.3.3 that more than one syntax element shares, read as HM's TDecSbac reads them. A
// fixed-length code is HevcCabacDecoder.DecodeBypassBins. Where HM's loops have no bound, the bound here is the
// largest value a conforming stream can send, and a longer prefix is malformed.
internal static class HevcBinarization
{
    // H.265 7.4.9.11 keeps every TransCoeffLevel within 16 bits, so coeff_abs_level_remaining is at most 32767; at any
    // Rice parameter a prefix of 18 ones already starts above that ((2^15 + 2) << cRiceParam).
    internal const int MaxEscapePrefix = 17;

    // A k-th order Exp-Golomb prefix past this many places would leave a 31-bit value.
    private const int MaxExpGolombPlaces = 30;

    // xReadUnaryMaxSymbol: truncated unary with cMax maximum, the first bin on contexts[0] and the rest on
    // contexts[offset] (TR with cRiceParam 0, as cu_qp_delta_abs's prefix).
    internal static int ReadUnaryMax(HevcCabacDecoder decoder, Span<byte> contexts, int offset, int maximum)
    {
        if (maximum == 0)
            return 0;
        int symbol = decoder.DecodeBin(ref contexts[0]);
        if (symbol == 0 || maximum == 1)
            return symbol;
        symbol = 0;
        int more;
        do
        {
            more = decoder.DecodeBin(ref contexts[offset]);
            symbol++;
        } while (more != 0 && symbol < maximum - 1);
        if (more != 0 && symbol == maximum - 1)
            symbol++;
        return symbol;
    }

    // xReadEpExGolomb: 9.3.3.3's k-th order Exp-Golomb code in bypass bins.
    internal static int ReadExpGolomb(HevcCabacDecoder decoder, int order)
    {
        int symbol = 0;
        int places = order;
        while (decoder.DecodeBypass() != 0)
        {
            if (places == MaxExpGolombPlaces)
                throw new MalformedFileException("An HEVC Exp-Golomb prefix is longer than any value it can code.");
            symbol += 1 << places++;
        }
        if (places > 0)
            symbol += (int)decoder.DecodeBypassBins(places);
        return symbol;
    }

    // xReadCoefRemainExGolomb without the range extensions' limited prefix: 9.3.3.11's coeff_abs_level_remaining, a
    // TR prefix of cMax 4 << cRiceParam and an EG(cRiceParam + 1) suffix, its unary parts counted together.
    internal static int ReadCoeffAbsLevelRemaining(HevcCabacDecoder decoder, int riceParam)
    {
        int prefix = 0;
        while (decoder.DecodeBypass() != 0)
        {
            if (++prefix > MaxEscapePrefix)
                throw new MalformedFileException("An HEVC coeff_abs_level_remaining prefix is longer than its limit.");
        }
        if (prefix < 3)
            return (prefix << riceParam) + (int)decoder.DecodeBypassBins(riceParam);
        return (((1 << (prefix - 3)) + 3 - 1) << riceParam) + (int)decoder.DecodeBypassBins(prefix - 3 + riceParam);
    }

    // parseLastSignificantXY for a square block: last_sig_coeff_x_prefix and _y_prefix on lastX and lastY (each
    // HevcContexts' 30-context block), then their bypass suffixes. scanIdx 2 (vertical) swaps the two.
    internal static (int X, int Y) ReadLastSignificantPosition(
        HevcCabacDecoder decoder,
        Span<byte> lastX,
        Span<byte> lastY,
        int log2Size,
        bool chroma,
        int scanIdx
    )
    {
        int converted = log2Size - 2;
        int start = chroma ? 15 : 0;
        int offset = start + (chroma ? 0 : (converted * 3) + ((converted + 1) >> 2));
        int shift = chroma ? converted : (converted + 3) >> 2;
        int groups = GroupIdx[(1 << log2Size) - 1];

        int x = 0;
        while (x < groups && decoder.DecodeBin(ref lastX[offset + (x >> shift)]) != 0)
            x++;
        int y = 0;
        while (y < groups && decoder.DecodeBin(ref lastY[offset + (y >> shift)]) != 0)
            y++;

        if (x > 3)
            x = MinInGroup[x] + (int)decoder.DecodeBypassBins((x - 2) >> 1);
        if (y > 3)
            y = MinInGroup[y] + (int)decoder.DecodeBypassBins((y - 2) >> 1);
        return scanIdx == 2 ? (y, x) : (x, y);
    }

    // g_uiGroupIdx and g_uiMinInGroup: the prefix group of each position and the first position of each group.
    private static ReadOnlySpan<byte> GroupIdx =>
        [0, 1, 2, 3, 4, 4, 5, 5, 6, 6, 6, 6, 7, 7, 7, 7, 8, 8, 8, 8, 8, 8, 8, 8, 9, 9, 9, 9, 9, 9, 9, 9];

    private static ReadOnlySpan<byte> MinInGroup => [0, 1, 2, 3, 4, 6, 8, 12, 16, 24];
}
