namespace Darkraise.Imaging.Formats.Psd;

/// <summary>
/// The encoding half of PSD compression method 1; <see cref="PsdRle"/> is the decoder it must satisfy.
/// </summary>
internal static class PsdPackBits
{
    private const int MaxPacket = 128;

    public static byte[] EncodeRow(ReadOnlySpan<byte> row)
    {
        // Worst case is all literals: one control byte per 128 data bytes.
        var packed = new byte[row.Length + ((row.Length + MaxPacket - 1) / MaxPacket)];
        int written = 0;
        int i = 0;
        while (i < row.Length)
        {
            int run = RunLength(row, i);
            if (run >= 3)
            {
                packed[written++] = (byte)(257 - run);
                packed[written++] = row[i];
                i += run;
                continue;
            }

            // A run of two stays inside the literal: splitting it out would cost a control byte and
            // break the literal around it, saving nothing.
            int start = i;
            while (i < row.Length && i - start < MaxPacket && !StartsRepeat(row, i))
            {
                i++;
            }
            int count = i - start;
            packed[written++] = (byte)(count - 1);
            row.Slice(start, count).CopyTo(packed.AsSpan(written));
            written += count;
        }
        return packed.AsSpan(0, written).ToArray();
    }

    private static int RunLength(ReadOnlySpan<byte> row, int at)
    {
        int end = Math.Min(row.Length, at + MaxPacket);
        int i = at + 1;
        while (i < end && row[i] == row[at])
        {
            i++;
        }
        return i - at;
    }

    private static bool StartsRepeat(ReadOnlySpan<byte> row, int at) =>
        at + 2 < row.Length && row[at] == row[at + 1] && row[at] == row[at + 2];
}
