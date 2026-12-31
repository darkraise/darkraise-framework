using Darkraise.Imaging;

namespace Darkraise.Archives.Rar;

/// <summary>Reads how long the codes of a block are.</summary>
internal static class RarTables
{
    /// <summary>The lengths of the code that the other lengths are written in: four bits each, zeros in runs.</summary>
    internal static void ReadLengths(RarBits bits, Span<byte> lengths)
    {
        for (int i = 0; i < lengths.Length; )
        {
            int length = (int)bits.Read(4);
            if (length < 15)
            {
                lengths[i++] = (byte)length;
                continue;
            }

            int zeros = (int)bits.Read(4);
            if (zeros == 0)
            {
                lengths[i++] = 15;
                continue;
            }

            int end = Math.Min(i + zeros + 2, lengths.Length);
            lengths[i..end].Clear();
            i = end;
        }
    }

    /// <summary>The lengths of the other codes; they may be added to the ones that are there.</summary>
    internal static void ReadCodes(RarBits bits, RarCode code, Span<byte> lengths, bool isAdded)
    {
        for (int i = 0; i < lengths.Length; )
        {
            int symbol = bits.Read(code);
            if (symbol < 16)
            {
                lengths[i] = (byte)(((isAdded ? lengths[i] : 0) + symbol) & 15);
                i++;
                continue;
            }

            int count = (symbol & 1) == 0 ? (int)bits.Read(3) + 3 : (int)bits.Read(7) + 11,
                end = Math.Min(i + count, lengths.Length);
            if (symbol < 18 && i == 0)
                throw new MalformedFileException("The RAR data repeats a code length before the first one.");
            lengths[i..end].Fill(symbol < 18 ? lengths[i - 1] : (byte)0);
            i = end;
        }
    }
}
