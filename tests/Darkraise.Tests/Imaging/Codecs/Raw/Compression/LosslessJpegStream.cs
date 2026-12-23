using System.Numerics;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Compression;

// Writes a lossless JPEG stream from its differences. Table 0 has 5-bit codes and table 1 has 6-bit ones, each code the
// number of its category, 0 to 16. A test may change the fields it is about.
internal sealed class LosslessJpegStream
{
    private readonly List<byte> _data = [];
    private ulong _bits;
    private int _used;

    public byte Frame { get; init; } = 0xC3;

    public byte Precision { get; init; } = 8;

    public required int Width { get; init; }

    public required int Height { get; init; }

    public int Components { get; init; } = 1;

    public byte FirstFactors { get; init; } = 0x11;

    public byte Predictor { get; init; } = 1;

    public byte Transform { get; init; }

    public int Interval { get; init; }

    // The table of each component; the default gives the first one table 0 and the others table 1.
    public byte[] Tables { get; init; } = [0, 1, 1, 1];

    public static byte[] Table(int name, byte[] counts, byte[] values) =>
        [0xFF, 0xC4, 0, (byte)(3 + counts.Length + values.Length), (byte)name, .. counts, .. values];

    public byte[]? HuffmanTables { get; init; }

    public LosslessJpegStream Put(int value, int bits)
    {
        _bits = _bits << bits | (uint)value;
        _used += bits;
        while (_used >= 8)
        {
            _used -= 8;
            Append((byte)(_bits >> _used));
        }

        return this;
    }

    // One difference of up to 15 bits with the codes of a table.
    public LosslessJpegStream Difference(int table, int difference)
    {
        int category = 32 - BitOperations.LeadingZeroCount((uint)Math.Abs(difference));
        Put(category, 5 + table);
        return Put(difference < 0 ? difference + (1 << category) - 1 : difference, category);
    }

    // The differences of units: luma of them with table 0, then those of the other components with table 1.
    public LosslessJpegStream Units(int luma, int unit, params int[] differences)
    {
        for (int i = 0; i < differences.Length; i++)
            Difference(i % unit < luma ? 0 : 1, differences[i]);
        return this;
    }

    public LosslessJpegStream Marker(byte code)
    {
        if (_used > 0)
            Put((1 << (8 - _used)) - 1, 8 - _used);
        _data.AddRange([0xFF, code]);
        return this;
    }

    public byte[] ToArray()
    {
        Marker(0xD9);
        byte[] categories = [.. Enumerable.Range(0, 17).Select(value => (byte)value)];
        byte[] tables =
            HuffmanTables
            ??
            [
                .. Table(0, [0, 0, 0, 0, 17, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], categories),
                .. Table(1, [0, 0, 0, 0, 0, 17, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], categories),
            ];
        List<byte> stream = [0xFF, 0xD8, .. tables];
        stream.AddRange([0xFF, Frame, 0, (byte)(8 + 3 * Components), Precision]);
        stream.AddRange([(byte)(Height >> 8), (byte)Height, (byte)(Width >> 8), (byte)Width, (byte)Components]);
        for (int i = 0; i < Components; i++)
            stream.AddRange([(byte)(i + 1), i == 0 ? FirstFactors : (byte)0x11, 0]);
        if (Interval != 0)
            stream.AddRange([0xFF, 0xDD, 0, 4, (byte)(Interval >> 8), (byte)Interval]);
        stream.AddRange([0xFF, 0xDA, 0, (byte)(6 + 2 * Components), (byte)Components]);
        for (int i = 0; i < Components; i++)
            stream.AddRange([(byte)(i + 1), (byte)(Tables[i] << 4)]);
        stream.AddRange([Predictor, 0, Transform]);
        return [.. stream, .. _data];
    }

    private void Append(byte value)
    {
        _data.Add(value);
        if (value == 0xFF)
            _data.Add(0);
    }
}
