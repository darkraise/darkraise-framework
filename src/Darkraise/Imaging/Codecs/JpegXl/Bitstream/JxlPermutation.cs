// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/coeff_order.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Bitstream;

// A permutation coded as a Lehmer code (§C.3.2), as the TOC and the coefficient orders store it; DecodeLehmerCode is
// lehmer_code.h's.
internal static class JxlPermutation
{
    public const int Contexts = 8;

    // A stream of its own: histograms, the permutation, and the ANS final state; charge is told the bytes the
    // histograms take before each is allocated.
    public static int[] Decode(JxlBitReader reader, int skip, int size, Action<long> charge)
    {
        var decoder = JxlEntropyDecoder.Read(reader, Contexts, size + 64L, charge);
        int[] order = Read(decoder, skip, size);
        decoder.CheckFinalState();
        return order;
    }

    public static int[] Read(JxlEntropyDecoder decoder, int skip, int size)
    {
        ArgumentNullException.ThrowIfNull(decoder);
        uint[] lehmer = new uint[size];
        long end = (long)decoder.ReadHybridUint(Context((uint)size)) + skip;
        if (end > size)
        {
            throw new MalformedFileException($"A JPEG XL permutation of {size} entries codes {end} of them.");
        }

        uint last = 0;
        for (int i = skip; i < end; i++)
        {
            lehmer[i] = decoder.ReadHybridUint(Context(last));
            last = lehmer[i];
            if (lehmer[i] >= size - i)
            {
                throw new MalformedFileException("A JPEG XL permutation holds an invalid Lehmer code.");
            }
        }

        return DecodeLehmerCode(lehmer);
    }

    // The token of the value under the hybrid uint configuration (0, 0, 0): 0 for 0, else 1 + floor(log2(value)).
    private static int Context(uint value) =>
        Math.Min(value == 0 ? 0 : 1 + System.Numerics.BitOperations.Log2(value), Contexts - 1);

    // Each code is the rank among the values not yet taken; a Fenwick tree over the padded size finds it.
    private static int[] DecodeLehmerCode(uint[] code)
    {
        int n = code.Length;
        int log2n = JxlBitReader.CeilLog2Nonzero((uint)n);
        int padded = 1 << log2n;
        uint[] temp = new uint[padded];
        for (int i = 0; i < padded; i++)
        {
            temp[i] = (uint)((i + 1) & -(i + 1));
        }

        int[] permutation = new int[n];
        for (int i = 0; i < n; i++)
        {
            uint rank = code[i] + 1;
            int bit = padded;
            int next = 0;
            for (int level = 0; level <= log2n; level++)
            {
                int candidate = next + bit;
                bit >>= 1;
                if (candidate - 1 < padded && temp[candidate - 1] < rank)
                {
                    next = candidate;
                    rank -= temp[candidate - 1];
                }
            }

            permutation[i] = next;
            next++;
            while (next <= padded)
            {
                temp[next - 1]--;
                next += next & -next;
            }
        }

        return permutation;
    }
}
