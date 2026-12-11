// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jchuff.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Jpeg;

// jchuff.c's jpeg_gen_optimal_table: Huffman's procedure over the nonzero counts plus the pseudo-symbol 256 (count 1),
// ties going to the later symbol, then the Annex K.2 adjustment to 16-bit codes and the pseudo-symbol's removal. The
// values are ordered by the lengths before that adjustment, as in the C code.
internal static class JpegGenOptimalTable
{
    private const int MaxCodeLength = 32;
    private const long Merged = 1_000_000_001L;

    // frequencies holds the counts of symbols 0-255 (an entry 256 is ignored); bits receives bits[0..16] and values
    // the symbols sorted by code length.
    public static void Build(ReadOnlySpan<long> frequencies, Span<byte> bits, Span<byte> values)
    {
        if (frequencies.Length < 256)
            throw new ArgumentException("The counts cover symbols 0-255.", nameof(frequencies));
        if (bits.Length < 17)
            throw new ArgumentException("bits holds entries 0-16.", nameof(bits));
        if (values.Length < 256)
            throw new ArgumentException("values holds 256 symbols.", nameof(values));

        Span<long> freq = stackalloc long[257];
        Span<int> codeSize = stackalloc int[257];
        Span<int> nonzeroIndex = stackalloc int[257];
        Span<int> others = stackalloc int[257];
        Span<int> counts = stackalloc int[MaxCodeLength + 2];
        Span<int> bitPosition = stackalloc int[MaxCodeLength + 1];
        codeSize.Clear();
        counts.Clear();
        others.Fill(-1);

        int symbols = 0;
        for (int i = 0; i < 257; i++)
        {
            long count = i < 256 ? frequencies[i] : 1;
            if (count != 0)
            {
                nonzeroIndex[symbols] = i;
                freq[symbols] = count;
                symbols++;
            }
        }

        for (; ; )
        {
            int c1 = -1,
                c2 = -1;
            long v = 1_000_000_000L,
                v2 = 1_000_000_000L;
            for (int i = 0; i < symbols; i++)
            {
                if (freq[i] <= v2)
                {
                    if (freq[i] <= v)
                    {
                        c2 = c1;
                        v2 = v;
                        v = freq[i];
                        c1 = i;
                    }
                    else
                    {
                        v2 = freq[i];
                        c2 = i;
                    }
                }
            }
            if (c2 < 0)
                break;

            freq[c1] += freq[c2];
            freq[c2] = Merged;
            codeSize[c1]++;
            while (others[c1] >= 0)
            {
                c1 = others[c1];
                codeSize[c1]++;
            }
            others[c1] = c2;
            codeSize[c2]++;
            while (others[c2] >= 0)
            {
                c2 = others[c2];
                codeSize[c2]++;
            }
        }

        for (int i = 0; i < symbols; i++)
        {
            if (codeSize[i] > MaxCodeLength)
                throw new InvalidOperationException("A Huffman code length exceeds 32 bits.");
            counts[codeSize[i]]++;
        }

        int p = 0;
        for (int i = 1; i <= MaxCodeLength; i++)
        {
            bitPosition[i] = p;
            p += counts[i];
        }

        int length;
        for (length = MaxCodeLength; length > 16; length--)
        {
            while (counts[length] > 0)
            {
                int j = length - 2;
                while (counts[j] == 0)
                    j--;
                counts[length] -= 2;
                counts[length - 1]++;
                counts[j + 1] += 2;
                counts[j]--;
            }
        }
        while (counts[length] == 0)
            length--;
        counts[length]--;

        for (int i = 0; i <= 16; i++)
            bits[i] = (byte)counts[i];
        for (int i = 0; i < symbols - 1; i++)
        {
            values[bitPosition[codeSize[i]]] = (byte)nonzeroIndex[i];
            bitPosition[codeSize[i]]++;
        }
    }
}
