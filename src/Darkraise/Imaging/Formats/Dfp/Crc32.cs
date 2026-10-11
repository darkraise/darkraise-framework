namespace Darkraise.Imaging.Formats.Dfp;

// IEEE 802.3 CRC-32 (reflected, polynomial 0xEDB88320) — the ZIP/PNG variant. Recorded per stored tile in the
// manifest tile map so a reader can verify a chunk slice before decoding it (doc 10 §The .dfp container). The
// same algorithm the recovery store (doc 11) shares, kept table-driven and allocation-free.
internal static class Crc32
{
    private static readonly uint[] Table = BuildTable();

    public static uint Compute(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in data)
            crc = (crc >> 8) ^ Table[(crc ^ b) & 0xFF];
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }
}
