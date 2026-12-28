using Darkraise.Imaging.Codecs;

namespace Darkraise.Video.Vp9.Encoding;

/// <summary>Writes what stands at the beginning of a frame, as <see cref="Vp9Header.Read"/> takes it.</summary>
/// <remarks>After the VP9 bitstream specification, 6.2, and vp9_bitstream.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal static class Vp9HeaderWriter
{
    /// <summary>Writes the header of a frame that shows a picture again.</summary>
    internal static byte[] WriteShown(int kept, int depth)
    {
        var bits = new HeaderBitWriter();
        WriteProfile(bits, depth);
        bits.Write(true);
        bits.Write(kept, 3);
        return bits.ToArray();
    }

    /// <summary>Writes the header of a frame, whose odds take <see cref="Vp9Header.OddsLength"/> bytes behind it.</summary>
    internal static byte[] Write(Vp9Header header)
    {
        var bits = new HeaderBitWriter();
        WriteProfile(bits, header.Format.Depth);
        bits.Write(false);
        bits.Write(!header.IsKey);
        bits.Write(header.IsShown);
        bits.Write(header.IsResilient);
        if (header.IsKey)
        {
            bits.Write(0x498342, 24);
            WriteFormat(bits, header);
            bits.Write(header.Width - 1, 16);
            bits.Write(header.Height - 1, 16);
            bits.Write(false);
        }
        else
        {
            if (!header.IsShown)
                bits.Write(false);
            if (!header.IsResilient)
                bits.Write(0, 2);
            bits.Write(header.Kept, 8);
            for (int i = 0; i < 3; i++)
            {
                bits.Write(header.References[i], 3);
                bits.Write(header.IsLater[i + 1]);
            }

            // It has the size of the first of them.
            bits.Write(true);
            bits.Write(false);
            bits.Write(header.HasFinePrecision);
            bits.Write(header.Filter == Vp9Header.ChosenFilter);
            if (header.Filter != Vp9Header.ChosenFilter)
                bits.Write(header.Filter < 2 ? 1 - header.Filter : header.Filter, 2);
        }

        if (!header.IsResilient)
        {
            bits.Write(header.KeepsOdds);
            bits.Write(!header.Learns);
        }

        bits.Write(header.Odds, 2);
        bits.Write(header.Level, 6);
        bits.Write(header.Sharpness, 3);
        // How the levels of the pictures differ is what a video begins with.
        bits.Write(header.HasLevelChanges);
        if (header.HasLevelChanges)
            bits.Write(false);
        bits.Write(header.Step, 8);
        foreach (int change in (ReadOnlySpan<int>)[header.MeanStep, header.ColourMeanStep, header.ColourStep])
        {
            bits.Write(change != 0);
            if (change != 0)
                bits.WriteSigned(change, 4);
        }

        // No segments.
        bits.Write(false);
        WriteTiles(bits, header);
        bits.Write(header.OddsLength, 16);
        return bits.ToArray();
    }

    private static void WriteProfile(HeaderBitWriter bits, int depth)
    {
        bits.Write(2, 2);
        bits.Write(false);
        bits.Write(depth > 8);
    }

    private static void WriteFormat(HeaderBitWriter bits, Vp9Header header)
    {
        if (header.Format.Depth > 8)
            bits.Write(header.Format.Depth == 12);
        bits.Write(SpaceOf(header.Color), 3);
        bits.Write(header.Color is { FullRange: true });
    }

    private static int SpaceOf(CicpColour? color) =>
        color?.Matrix switch
        {
            1 => 2,
            5 or 6 => 1,
            7 => 4,
            9 => 5,
            _ => 0,
        };

    private static void WriteTiles(HeaderBitWriter bits, Vp9Header header)
    {
        (int least, int most) = header.TileLimits;
        for (int i = least; i < header.TileColumns; i++)
            bits.Write(true);
        if (header.TileColumns < most)
            bits.Write(false);
        bits.Write(false);
    }
}
