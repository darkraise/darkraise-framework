namespace Darkraise.Audio.Mpeg;

/// <summary>What a frame of layer III says of a part of 576 samples of a channel.</summary>
internal struct MpegGranule
{
    internal const int ShortBlocks = 2;
    internal const int StopBlocks = 3;

    internal int Bits;
    internal int BigValues;
    internal int Gain;
    internal int ScaleSizes;
    internal int BlockType;
    internal bool IsMixed;
    internal int LongBands;
    internal int ShortBands;
    internal (int First, int Second, int Third) Tables;
    internal (int First, int Second, int Third) Regions;
    internal (int First, int Second, int Third) BlockGains;
    internal bool IsLifted;
    internal int ScaleShift;
    internal bool HasSecondQuads;
    internal int Kept;
    internal int RateRow;

    /// <summary>The widths of the bands, up to a 0.</summary>
    internal readonly ReadOnlySpan<byte> Widths =>
        ShortBands == 0 ? MpegTables.LongBands.Slice(RateRow * 23, 23)
        : LongBands == 0 ? MpegTables.ShortBands.Slice(RateRow * 40, 40)
        : MpegTables.MixedBands.Slice(RateRow * 40, 40);

    /// <summary>Reads what is told of all parts of a frame.</summary>
    /// <param name="bits">The frame behind its header.</param>
    /// <param name="header">The header.</param>
    /// <param name="granules">Gets the parts: the channels of the first half, then those of the second.</param>
    /// <returns>How many bytes before the frame its data begins; -1 when it is damaged.</returns>
    internal static int Read(ref MpegBits bits, in MpegHeader header, Span<MpegGranule> granules)
    {
        int channels = header.Channels,
            count = channels,
            kept = 0,
            sum = 0,
            back;
        // The first of the nine rates has the same bands as the second.
        int row = header.RateIndex + (header.Version >> 1 & 1) * 3 + (header.Version & 1) * 3;
        row -= row != 0 ? 1 : 0;
        if (header.IsFirstVersion)
        {
            count *= 2;
            back = bits.Read(9);
            kept = bits.Read(7 + count);
        }
        else
        {
            back = bits.Read(8 + count) >> count;
        }

        for (int i = 0; i < count; i++)
        {
            ref MpegGranule own = ref granules[i];
            own = new MpegGranule { RateRow = row, LongBands = 22 };
            if (header.IsMono)
                kept <<= 4;
            own.Bits = bits.Read(12);
            sum += own.Bits;
            own.BigValues = bits.Read(9);
            if (own.BigValues > 288)
                return -1;
            own.Gain = bits.Read(8);
            own.ScaleSizes = bits.Read(header.IsFirstVersion ? 4 : 9);
            int tables;
            if (bits.Read(1) != 0)
            {
                own.BlockType = bits.Read(2);
                if (own.BlockType == 0)
                    return -1;
                own.IsMixed = bits.Read(1) != 0;
                own.Regions = (7, 255, 0);
                if (own.BlockType == ShortBlocks)
                {
                    kept &= 0x0F0F;
                    if (own.IsMixed)
                    {
                        (own.LongBands, own.ShortBands) = (header.IsFirstVersion ? 8 : 6, 30);
                    }
                    else
                    {
                        own.Regions = (8, 255, 0);
                        (own.LongBands, own.ShortBands) = (0, 39);
                    }
                }

                tables = bits.Read(10) << 5;
                own.BlockGains = (bits.Read(3), bits.Read(3), bits.Read(3));
            }
            else
            {
                tables = bits.Read(15);
                own.Regions = (bits.Read(4), bits.Read(3), 255);
            }

            own.Tables = (tables >> 10, tables >> 5 & 31, tables & 31);
            own.IsLifted = header.IsFirstVersion ? bits.Read(1) != 0 : own.ScaleSizes >= 500;
            own.ScaleShift = bits.Read(1) + 1;
            own.HasSecondQuads = bits.Read(1) != 0;
            own.Kept = kept >> 12 & 15;
            kept <<= 4;
        }

        return sum + bits.Position > bits.Length + back * 8 ? -1 : back;
    }
}
