namespace Darkraise.Audio.Opus.Silk;

/// <summary>The places in the spectrum from which a filter is made.</summary>
/// <param name="isWide">Whether the sound is of 16 kHz.</param>
internal readonly ref struct SilkSpectrum(bool isWide)
{
    private const int Most = 4;
    private const int TableLength = 2 * Most + 1;

    private static ReadOnlySpan<byte> Beyond => [100, 40, 16, 7, 3, 1, 0];

    internal int Order => isWide ? 16 : 10;

    private ReadOnlySpan<byte> First => isWide ? SilkTables.WideFirst : SilkTables.NarrowFirst;

    private ReadOnlySpan<byte> Second => isWide ? SilkTables.WideSecond : SilkTables.NarrowSecond;

    private ReadOnlySpan<byte> Select => isWide ? SilkTables.WideSelect : SilkTables.NarrowSelect;

    private ReadOnlySpan<byte> Predictions => isWide ? SilkTables.WidePredict : SilkTables.NarrowPredict;

    private ReadOnlySpan<byte> Shapes => isWide ? SilkTables.WideShapes : SilkTables.NarrowShapes;

    private ReadOnlySpan<short> Weights => isWide ? SilkTables.WideWeights : SilkTables.NarrowWeights;

    private ReadOnlySpan<short> Gaps => isWide ? SilkTables.WideGaps : SilkTables.NarrowGaps;

    /// <summary>Reads the shape and a step for each of its numbers.</summary>
    internal void Read(OpusRangeDecoder range, bool isVoiced, Span<sbyte> steps)
    {
        const int ShapeCount = 32;
        Span<int> tables = stackalloc int[SilkFilter.MostOrder];
        Span<byte> predictions = stackalloc byte[SilkFilter.MostOrder];
        steps[0] = (sbyte)range.ReadChoice(First[(isVoiced ? ShapeCount : 0)..]);
        Unpack(steps[0], tables, predictions);
        for (int i = 0; i < Order; i++)
        {
            int step = range.ReadChoice(Second[tables[i]..]);
            if (step == 0)
                step -= range.ReadChoice(Beyond);
            else if (step == 2 * Most)
                step += range.ReadChoice(Beyond);
            steps[i + 1] = (sbyte)(step - Most);
        }
    }

    /// <summary>Makes the places, with 15 bits behind the point.</summary>
    internal void Decode(ReadOnlySpan<sbyte> steps, Span<short> places)
    {
        const int Level = 102;
        int order = Order,
            size = isWide ? 9830 : 11_796,
            value = 0;
        Span<int> tables = stackalloc int[SilkFilter.MostOrder];
        Span<byte> predictions = stackalloc byte[SilkFilter.MostOrder];
        Unpack(steps[0], tables, predictions);
        ReadOnlySpan<byte> shape = Shapes.Slice(steps[0] * order, order);
        ReadOnlySpan<short> weights = Weights.Slice(steps[0] * order, order);
        for (int i = order - 1; i >= 0; i--)
        {
            int predicted = (short)value * predictions[i] >> 8,
                step = steps[i + 1] << 10;
            step -= Math.Sign(step) * Level;
            value = predicted + (int)((long)step * size >> 16);
            places[i] = (short)Math.Clamp((((short)value << 14) / weights[i]) + (shape[i] << 7), 0, short.MaxValue);
        }

        KeepApart(places[..order]);
    }

    private void Unpack(int shape, Span<int> tables, Span<byte> predictions)
    {
        int order = Order;
        ReadOnlySpan<byte> own = Select.Slice(shape * order / 2, order / 2);
        for (int i = 0; i < order; i++)
        {
            int entry = own[i / 2] >> (4 * (i & 1));
            tables[i] = (entry >> 1 & 7) * TableLength;
            predictions[i] = Predictions[i + (entry & 1) * (order - 1)];
        }
    }

    // Places too near to each other would make the filter ring.
    private void KeepApart(Span<short> places)
    {
        const int MostTries = 20,
            One = 1 << 15;
        ReadOnlySpan<short> gaps = Gaps;
        int order = places.Length;
        for (int i = 0; i < MostTries; i++)
        {
            int least = places[0] - gaps[0],
                at = 0;
            for (int k = 1; k < order; k++)
            {
                int room = places[k] - (places[k - 1] + gaps[k]);
                if (room < least)
                    (least, at) = (room, k);
            }

            int last = One - (places[order - 1] + gaps[order]);
            if (last < least)
                (least, at) = (last, order);
            if (least >= 0)
                return;
            if (at == 0)
            {
                places[0] = gaps[0];
            }
            else if (at == order)
            {
                places[order - 1] = (short)(One - gaps[order]);
            }
            else
            {
                int low = gaps[at] >> 1,
                    high = One - (gaps[at] >> 1);
                foreach (short gap in gaps[..at])
                    low += gap;
                foreach (short gap in gaps[(at + 1)..(order + 1)])
                    high -= gap;
                int middle = SilkMath.Round(places[at - 1] + places[at], 1);
                // The limits may have changed places.
                middle = low > high ? Math.Clamp(middle, high, low) : Math.Clamp(middle, low, high);
                places[at - 1] = (short)((short)middle - (gaps[at] >> 1));
                places[at] = (short)(places[at - 1] + gaps[at]);
            }
        }

        places.Sort();
        places[0] = Math.Max(places[0], gaps[0]);
        for (int i = 1; i < order; i++)
            places[i] = Math.Max(places[i], SilkMath.Clamp16(places[i - 1] + gaps[i]));
        places[order - 1] = (short)Math.Min(places[order - 1], One - gaps[order]);
        for (int i = order - 2; i >= 0; i--)
            places[i] = (short)Math.Min(places[i], places[i + 1] - gaps[i + 1]);
    }
}
