using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.MediumFormat;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw.MediumFormat;

// Small IIQ files written tag by tag, without a TIFF around them.
internal sealed class IiqTestFile(bool little = true)
{
    public const int Width = 64;
    public const int Height = 40;
    public const int SplitColumn = 32;
    public const int SplitRow = 20;

    private readonly SortedDictionary<uint, (uint Length, uint Value, byte[]? Block)> _entries = [];

    // Samples of 14 bits without a pattern.
    public static ushort[] Samples { get; } =
    [.. CameraStream.Noise(Width * Height * 2, 7).Chunk(2).Select(pair => (ushort)((pair[0] | pair[1] << 8) & 0x3FFF))];

    // A sound file of plain words, lit from column 4 and row 2 on.
    public static IiqTestFile Plain(bool little = true)
    {
        var file = new IiqTestFile(little);
        return file.Number(0x108, Width)
            .Number(0x109, Height)
            .Number(0x10a, 4)
            .Number(0x10b, 2)
            .Number(0x10c, Width - 4)
            .Number(0x10d, Height - 2)
            .Number(0x10e, 0)
            .Block(0x10f, file.Words([.. Samples.Select(sample => (int)sample)]))
            .Number(0x210, 25.5f)
            .Number(0x222, SplitColumn)
            .Number(0x224, SplitRow)
            .Block(0x301, "Made, by a test\0"u8.ToArray());
    }

    // The same samples in the compressed form: every row states its lengths once, as 14 bits, which means whole samples. The
    // columns that are left when the row is no whole groups of eight have no length.
    public static IiqTestFile Compressed(uint format, bool little = true, int columns = Width)
    {
        IiqTestFile file = Plain(little).Number(0x10e, format).Number(0x108, (uint)columns).Number(0x10c, (uint)columns - 4);
        List<byte> stream = [];
        List<int> starts = [];
        for (int y = 0; y < Height; y++)
        {
            starts.Add(stream.Count);
            var bits = new BitWords();
            for (int x = 0; x < columns; x++)
            {
                if (x % 8 == 0 && columns - x >= 8)
                    bits.Put(x == 0 ? 0u : 3u, x == 0 ? 12 : 2);
                bits.Put(Samples[y * Width + x], 16);
            }

            stream.AddRange(bits.ToBytes(little));
        }

        return file.Block(0x10f, [.. stream]).Block(0x21c, file.Numbers([.. starts]));
    }

    public IiqTestFile Number(uint tag, uint value)
    {
        _entries[tag] = (4, value, null);
        return this;
    }

    public IiqTestFile Number(uint tag, float value) => Number(tag, BitConverter.SingleToUInt32Bits(value));

    public IiqTestFile Block(uint tag, byte[] bytes)
    {
        _entries[tag] = ((uint)bytes.Length, 0, bytes);
        return this;
    }

    public IiqTestFile Corrected(params (uint Tag, byte[] Data)[] corrections)
    {
        const int Head = 16;
        byte[] data = [.. corrections.SelectMany(correction => correction.Data)];
        List<int> directory = [corrections.Length, 0];
        int at = Head;
        foreach ((uint tag, byte[] bytes) in corrections)
        {
            directory.AddRange([(int)tag, bytes.Length, at]);
            at += bytes.Length;
        }

        return Block(0x110, [.. Mark, .. Numbers(1, at, 0), .. data, .. Numbers([.. directory])]);
    }

    public byte[] Words(params int[] values)
    {
        byte[] bytes = new byte[values.Length * 2];
        for (int i = 0; i < values.Length; i++)
        {
            if (little)
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2), (ushort)values[i]);
            else
                BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(i * 2), (ushort)values[i]);
        }

        return bytes;
    }

    public byte[] Numbers(params int[] values)
    {
        byte[] bytes = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++)
        {
            if (little)
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4), values[i]);
            else
                BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(i * 4), values[i]);
        }

        return bytes;
    }

    public byte[] Floats(params float[] values) => Numbers([.. values.Select(BitConverter.SingleToInt32Bits)]);

    public byte[] Build()
    {
        const int Head = 12;
        List<byte> blocks = [];
        List<int> directory = [_entries.Count, 0];
        foreach ((uint tag, (uint length, uint value, byte[]? block)) in _entries)
        {
            directory.AddRange([(int)tag, 4, (int)length, block is null ? (int)value : Head + blocks.Count]);
            blocks.AddRange(block ?? []);
        }

        return [.. Mark, .. Numbers(0x52617743, Head + blocks.Count), .. blocks, .. Numbers([.. directory])];
    }

    public static RawFrame Read(byte[] file, int workers = 1) =>
        new PhaseOneReader().ReadFrame(ByteSource.FromMemory(file), CameraStream.Context(workers));

    private byte[] Mark => little ? "IIII"u8.ToArray() : "MMMM"u8.ToArray();
}

// Bits in words of 32, the highest first.
internal sealed class BitWords
{
    private readonly List<uint> _words = [];
    private int _left;

    public void Put(uint value, int count)
    {
        for (int bit = count - 1; bit >= 0; bit--)
        {
            if (_left == 0)
            {
                _words.Add(0);
                _left = 32;
            }

            _words[^1] |= (value >> bit & 1) << --_left;
        }
    }

    public byte[] ToBytes(bool little)
    {
        byte[] bytes = new byte[_words.Count * 4];
        for (int i = 0; i < _words.Count; i++)
        {
            if (little)
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), _words[i]);
            else
                BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(i * 4), _words[i]);
        }

        return bytes;
    }
}
