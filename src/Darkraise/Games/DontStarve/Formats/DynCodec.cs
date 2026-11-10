namespace Darkraise.Games.DontStarve.Formats;

/// <summary>
/// Decodes a DST .dyn skin bundle: each 8-byte block, while more than 8 bytes remain, takes input bytes
/// [5, 3, 6, 7, 4, 2, 0, 1] XORed with 0x8D..0x94; the final 1-8 bytes are stored as they are. Data that is already a
/// zip passes through.
/// </summary>
public static class DynCodec
{
    public static byte[] Decode(ReadOnlySpan<byte> data)
    {
        byte[] result = data.ToArray();
        if (data.Length >= 2 && data[0] == (byte)'P' && data[1] == (byte)'K')
            return result;
        ReadOnlySpan<byte> order = [5, 3, 6, 7, 4, 2, 0, 1];
        for (int off = 0; data.Length - off > 8; off += 8)
        for (int i = 0; i < 8; i++)
            result[off + i] = (byte)(data[off + order[i]] ^ (0x8D + i));
        return result;
    }
}
