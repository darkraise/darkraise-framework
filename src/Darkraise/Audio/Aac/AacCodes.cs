using System.Numerics;
using Darkraise.Audio.Flac;

namespace Darkraise.Audio.Aac;

/// <summary>Counts and writes the bits of values in each of the sets of codes.</summary>
internal static class AacCodes
{
    /// <summary>The greatest value that can be told.</summary>
    internal const int Most = 8191;

    /// <summary>How far apart two scale factors behind each other can be.</summary>
    internal const int FarthestFactor = 60;

    private const int Escaped = AacChannel.Escaped;

    private static readonly (uint[] Codes, byte[] Lengths)[] s_books = [.. AacTables.Spectrum.Select(book => book.List())];
    private static readonly (uint[] Codes, byte[] Lengths) s_factors = AacTables.Factors.List();

    // For the sets from 1: the greatest value.
    private static ReadOnlySpan<byte> Greatest => [0, 1, 1, 2, 2, 4, 4, 7, 7, 12, 12, 0];

    /// <summary>The first set that has a value; the one after it has the same, but for the last.</summary>
    internal static int FirstBook(int greatest) =>
        greatest switch
        {
            0 => 0,
            1 => 1,
            2 => 3,
            <= 4 => 5,
            <= 7 => 7,
            <= 12 => 9,
            _ => Escaped,
        };

    internal static bool CanHold(int book, int greatest) => book == Escaped || greatest <= Greatest[book];

    internal static int CountFactor(int step) => s_factors.Lengths[step + FarthestFactor];

    internal static void WriteFactor(FlacBitWriter bits, int step) =>
        bits.Write(s_factors.Codes[step + FarthestFactor], s_factors.Lengths[step + FarthestFactor]);

    /// <summary>How many bits values take that the set has.</summary>
    internal static int Count(int book, ReadOnlySpan<int> values)
    {
        byte[] lengths = s_books[book - 1].Lengths;
        int sum = 0;
        switch (book)
        {
            case 1 or 2:
                for (int i = 0; i + 3 < values.Length; i += 4)
                    sum += lengths[27 * values[i] + 9 * values[i + 1] + 3 * values[i + 2] + values[i + 3] + 40];
                return sum;
            case 3 or 4:
                for (int i = 0; i + 3 < values.Length; i += 4)
                {
                    (int a, int b, int c, int d) = (
                        Math.Abs(values[i]),
                        Math.Abs(values[i + 1]),
                        Math.Abs(values[i + 2]),
                        Math.Abs(values[i + 3])
                    );
                    sum +=
                        lengths[27 * a + 9 * b + 3 * c + d] + Math.Min(a, 1) + Math.Min(b, 1) + Math.Min(c, 1) + Math.Min(d, 1);
                }

                return sum;
            case 5 or 6:
                for (int i = 0; i + 1 < values.Length; i += 2)
                    sum += lengths[9 * values[i] + values[i + 1] + 40];
                return sum;
            case < Escaped:
                int range = Greatest[book] + 1;
                for (int i = 0; i + 1 < values.Length; i += 2)
                {
                    (int a, int b) = (Math.Abs(values[i]), Math.Abs(values[i + 1]));
                    sum += lengths[range * a + b] + Math.Min(a, 1) + Math.Min(b, 1);
                }

                return sum;
            default:
                for (int i = 0; i + 1 < values.Length; i += 2)
                {
                    (int a, int b) = (Math.Abs(values[i]), Math.Abs(values[i + 1]));
                    sum += lengths[17 * Math.Min(a, 16) + Math.Min(b, 16)] + Math.Min(a, 1) + Math.Min(b, 1);
                    if (a >= 16)
                        sum += 2 * BitOperations.Log2((uint)a) - 3;
                    if (b >= 16)
                        sum += 2 * BitOperations.Log2((uint)b) - 3;
                }

                return sum;
        }
    }

    internal static void Write(FlacBitWriter bits, int book, ReadOnlySpan<int> values)
    {
        (uint[] codes, byte[] lengths) = s_books[book - 1];
        bool isSigned = book is 1 or 2 or 5 or 6;
        int size = book < 5 ? 4 : 2,
            greatest = book == Escaped ? 16 : Greatest[book],
            range = isSigned ? 2 * greatest + 1 : greatest + 1;
        for (int at = 0; at < values.Length; at += size)
        {
            ReadOnlySpan<int> part = values.Slice(at, size);
            int code = 0;
            foreach (int value in part)
                code = code * range + (isSigned ? value + greatest : Math.Min(Math.Abs(value), greatest));
            bits.Write(codes[code], lengths[code]);
            if (isSigned)
                continue;
            foreach (int value in part)
            {
                if (value != 0)
                    bits.Write(value < 0 ? 1u : 0, 1);
            }

            if (book != Escaped)
                continue;
            foreach (int value in part)
            {
                uint amount = (uint)Math.Abs(value);
                if (amount < 16)
                    continue;
                int length = BitOperations.Log2(amount);
                bits.Write((1u << (length - 4)) - 1 << 1, length - 3);
                bits.Write(amount, length);
            }
        }
    }
}
