// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jcdctmgr.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;

namespace Darkraise.Imaging.Codecs.Dct;

/// <summary>A quantization table of 8 bits as <see cref="JpegFdct.Transform"/> divides by it.</summary>
internal sealed class JpegQuantizer
{
    /// <param name="table">64 values of 1 to 255 in natural order.</param>
    public JpegQuantizer(ReadOnlySpan<ushort> table)
    {
        JpegFdct.ComputeDivisors(table, Divisors);
        for (int i = 0; i < 64; i++)
        {
            if (table[i] is 0 or > 255)
                throw new ArgumentOutOfRangeException(nameof(table), table[i], "A quantizer is 1 to 255.");
            // The transform's magnitudes and half a divisor stay below 2^15, for which a reciprocal of 16 bits rounded up
            // gives the exact quotient.
            uint divisor = (uint)table[i] << 3;
            int bits = 32 - BitOperations.LeadingZeroCount(divisor - 1);
            Lanes[i] = (ushort)(((1u << (15 + bits)) + divisor - 1) / divisor);
            Lanes[64 + i] = (ushort)(divisor / 2);
            Lanes[128 + i] = (ushort)(1 << (17 - bits));
        }
    }

    /// <summary>The divisors of <see cref="JpegFdct.QuantizeScalar"/>.</summary>
    public int[] Divisors { get; } = new int[256];

    /// <summary>64 reciprocals, 64 halves of a divisor and 64 powers of two that stand for a shift to the right.</summary>
    public ushort[] Lanes { get; } = new ushort[192];
}
