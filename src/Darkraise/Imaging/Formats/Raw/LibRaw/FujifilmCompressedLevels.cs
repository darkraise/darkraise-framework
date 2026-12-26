// Origin: https://www.libraw.org LibRaw/src/decoders/fuji_compressed.cpp (setup_qlut, init_main_qtable, init_fuji_compr)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2016-2019 Alexey Danilchenko and 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

/// <summary>
/// How a sample's difference from its prediction is coded: in levels a step apart, with a context from two gradients.
/// </summary>
internal unsafe struct FujifilmCompressedLevels
{
    /// <summary>What a gradient, -max to max, counts for: -4 to 4. It points to the place of 0.</summary>
    public sbyte* Classes;

    /// <summary>The weight of the first gradient's class.</summary>
    public int Weight;

    /// <summary>Half the distance of two levels.</summary>
    public int Step;

    /// <summary>The number of levels.</summary>
    public int Count;

    /// <summary>The bits that hold any level.</summary>
    public int Bits;

    /// <summary>The fewest zeros after which a level is stored as it is.</summary>
    public int Escape;

    /// <summary>The classes of a sample of so many bits.</summary>
    public static int ClassCount(int sampleBits) => 2 * ((1 << sampleBits) - 1) + 1;

    /// <summary>The levels of <paramref name="step"/>; <paramref name="classes"/> are written.</summary>
    /// <param name="sampleBits">The bits of a sample.</param>
    /// <param name="step">Half the distance of two levels, 0-255.</param>
    /// <param name="weight">The weight of the first gradient's class.</param>
    /// <param name="classes">Room for <see cref="ClassCount"/> classes.</param>
    public static FujifilmCompressedLevels Create(int sampleBits, int step, int weight, sbyte* classes)
    {
        int max = (1 << sampleBits) - 1;
        ReadOnlySpan<int> bounds = [step + 1, 3 * step + 0x12, 5 * step + 0x43, 7 * step + 0x114, max + 1];
        sbyte* zero = classes + max;
        new Span<sbyte>(zero - step, 2 * step + 1).Clear();
        for (int i = 1; i < bounds.Length; i++)
        {
            int length = bounds[i] - bounds[i - 1];
            new Span<sbyte>(zero + bounds[i - 1], length).Fill((sbyte)i);
            new Span<sbyte>(zero - bounds[i] + 1, length).Fill((sbyte)-i);
        }

        int count = (max + 2 * step) / (2 * step + 1) + 1;
        int bits = 32 - BitOperations.LeadingZeroCount((uint)(count - 1));
        return new FujifilmCompressedLevels
        {
            Classes = zero,
            Weight = weight,
            Step = step,
            Count = count,
            Bits = bits,
            Escape = 4 * sampleBits - bits - 1,
        };
    }
}
