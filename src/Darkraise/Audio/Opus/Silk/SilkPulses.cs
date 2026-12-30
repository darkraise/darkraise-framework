namespace Darkraise.Audio.Opus.Silk;

/// <summary>Reads the pulses that are filtered to sound.</summary>
internal static class SilkPulses
{
    private const int BlockLength = 16;
    private const int MostBlocks = 20;

    /// <summary>Reads those of a frame, whose length is rounded up to blocks of 16.</summary>
    internal static void Read(OpusRangeDecoder range, Span<short> pulses, int kind, int offsetKind, int length)
    {
        const int Escape = 17,
            Densities = 10,
            CountsLength = 18;
        ReadOnlySpan<byte> bit = [120, 0];
        Span<int> sums = stackalloc int[MostBlocks],
            shifts = stackalloc int[MostBlocks];
        int density = range.ReadChoice(SilkTables.RateLevels[((kind >> 1) * 9)..]),
            blocks = (length + BlockLength - 1) / BlockLength;
        shifts.Clear();
        for (int i = 0; i < blocks; i++)
        {
            sums[i] = range.ReadChoice(SilkTables.PulseCounts[(density * CountsLength)..]);
            while (sums[i] == Escape)
            {
                // The tenth time there is no further one.
                shifts[i]++;
                sums[i] = range.ReadChoice(
                    SilkTables.PulseCounts[((Densities - 1) * CountsLength + (shifts[i] == 10 ? 1 : 0))..]
                );
            }
        }

        for (int i = 0; i < blocks; i++)
            Divide(range, pulses.Slice(i * BlockLength, BlockLength), sums[i]);
        for (int i = 0; i < blocks; i++)
        {
            if (shifts[i] == 0)
                continue;
            foreach (ref short pulse in pulses.Slice(i * BlockLength, BlockLength))
            {
                int value = pulse;
                for (int k = 0; k < shifts[i]; k++)
                    value = value << 1 | range.ReadChoice(bit);
                pulse = (short)value;
            }

            sums[i] |= shifts[i] << 5;
        }

        ReadOnlySpan<byte> signs = SilkTables.Signs[(7 * (offsetKind + (kind << 1)))..];
        Span<byte> table = stackalloc byte[2];
        for (int i = 0; i < blocks; i++)
        {
            if (sums[i] == 0)
                continue;
            table[0] = signs[Math.Min(sums[i] & 31, 6)];
            table[1] = 0;
            foreach (ref short pulse in pulses.Slice(i * BlockLength, BlockLength))
            {
                if (pulse > 0 && range.ReadChoice(table) == 0)
                    pulse = (short)-pulse;
            }
        }
    }

    // Tells for halves, then for theirs, how many of the pulses are in the first.
    private static void Divide(OpusRangeDecoder range, Span<short> pulses, int count)
    {
        if (count == 0)
        {
            pulses.Clear();
            return;
        }

        if (pulses.Length == 1)
        {
            pulses[0] = (short)count;
            return;
        }

        ReadOnlySpan<byte> table = pulses.Length switch
        {
            2 => SilkTables.Shell0,
            4 => SilkTables.Shell1,
            8 => SilkTables.Shell2,
            _ => SilkTables.Shell3,
        };
        int first = range.ReadChoice(table[SilkTables.ShellAt[count]..]),
            half = pulses.Length / 2;
        Divide(range, pulses[..half], first);
        Divide(range, pulses[half..], count - first);
    }
}
