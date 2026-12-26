// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxcodec/jbig2/jbig2_huffman_table.cpp, jbig2_huffman_decoder.cpp)
// Version: 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jbig2;

// A Huffman table of Annex B, immutable once made and shared freely.
internal sealed class Jbig2HuffmanTable
{
    // What a table costs beside its lines, which covers its arrays and objects: a kept table's cost bounds its memory.
    public const int Units = 4096 * Jbig2Work.UnitsPerByte;

    private const int QuickBits = 8;
    private const int MaxPrefixLength = 255;

    // The lines in the order of their codes, which B.3 assigns by length and then by place in the table.
    private readonly Line[] _lines;
    private readonly int _longest;
    private readonly uint[] _firstCode;
    private readonly int[] _firstLine;
    private readonly int[] _count;

    // For every start of QuickBits bits, the line and the length of the code it begins with, or a length of 0. No more
    // than 256 codes are so short, so their lines are the first 256.
    private readonly (byte Line, byte Length)[] _quick = new (byte, byte)[1 << QuickBits];

    // The lines whose prefix length is 0 have no code and are dropped.
    private Jbig2HuffmanTable(ReadOnlySpan<byte> prefixLengths, ReadOnlySpan<Line> lines, bool hasOutOfBand)
    {
        HasOutOfBand = hasOutOfBand;
        Span<int> count = stackalloc int[MaxPrefixLength + 1];
        count.Clear();
        foreach (byte length in prefixLengths)
        {
            count[length]++;
            _longest = Math.Max(_longest, length);
        }

        count[0] = 0;
        _count = count[..(_longest + 1)].ToArray();
        _firstCode = new uint[_longest + 1];
        _firstLine = new int[_longest + 1];
        ulong code = 0;
        int used = 0;
        for (int length = 1; length <= _longest; length++)
        {
            code = (code + (uint)_count[length - 1]) << 1;
            if (code > uint.MaxValue)
            {
                throw new MalformedFileException("A JBIG2 Huffman table has codes past 32 bits.");
            }

            _firstCode[length] = (uint)code;
            _firstLine[length] = used;
            used += _count[length];
        }

        _lines = AllocationHook.Allocate<Line>(used);
        Span<int> next = stackalloc int[MaxPrefixLength + 1];
        _firstLine.CopyTo(next);
        for (int i = 0; i < prefixLengths.Length; i++)
        {
            if (prefixLengths[i] != 0)
            {
                _lines[next[prefixLengths[i]]++] = lines.IsEmpty ? new Line(i, 0, LineKind.Range) : lines[i];
            }
        }

        // From the longest on, so that the shortest wins where the lengths of a damaged table overlap, as it does when
        // the bits are read one at a time.
        for (int length = Math.Min(_longest, QuickBits); length > 0; length--)
        {
            for (int i = 0; i < _count[length] && _firstCode[length] + i < 1 << length; i++)
            {
                int first = (int)(_firstCode[length] + i) << (QuickBits - length);
                _quick.AsSpan(first, 1 << (QuickBits - length)).Fill(((byte)(_firstLine[length] + i), (byte)length));
            }
        }
    }

    private enum LineKind : byte
    {
        // The value is the lowest one plus the bits that follow the prefix.
        Range,

        // Minus them.
        LowerRange,
        OutOfBand,
    }

    // Whether the table has an out-of-band line, which the widths of a symbol dictionary and the S deltas of a text
    // region need and no other use may have.
    public bool HasOutOfBand { get; }

    // Table B.1 to B.15.
    public static Jbig2HuffmanTable Standard(int number) => Jbig2HuffmanStandardTables.Get(number);

    // B.2: the table of a code table segment, from its whole data.
    public static Jbig2HuffmanTable Read(ReadOnlySpan<byte> data, Jbig2Work work)
    {
        if (data.Length < 9)
        {
            throw new MalformedFileException("A JBIG2 code table is cut in its header.");
        }

        bool hasOutOfBand = (data[0] & 1) != 0;
        int prefixBits = ((data[0] >> 1) & 7) + 1;
        int rangeBits = ((data[0] >> 4) & 7) + 1;
        int low = BinaryPrimitives.ReadInt32BigEndian(data[1..]);
        int high = BinaryPrimitives.ReadInt32BigEndian(data[5..]);
        if (low > high)
        {
            throw new MalformedFileException($"A JBIG2 code table runs from {low} to {high}.");
        }

        work.Charge(Units);
        var bits = new Jbig2BitReader(data[9..]);
        List<byte> prefixes = [];
        List<Line> lines = [];
        long current = low;
        do
        {
            // A line of a table is a row to the checkpoints.
            work.Check(Jbig2Checkpoint.Row, lines.Count);
            work.Charge(Jbig2Work.EntryUnits);
            prefixes.Add((byte)bits.ReadBits(prefixBits));
            uint range = bits.ReadBits(rangeBits);
            if (range >= 32)
            {
                throw new MalformedFileException($"A JBIG2 code table line has a range of {range} bits.");
            }

            lines.Add(new Line(current, (byte)range, LineKind.Range));
            current += 1L << (int)range;
        } while (current < high);

        work.ChargeSteps(3, Jbig2Work.EntryUnits);
        prefixes.Add((byte)bits.ReadBits(prefixBits));
        lines.Add(new Line(low - 1L, 32, LineKind.LowerRange));
        prefixes.Add((byte)bits.ReadBits(prefixBits));
        lines.Add(new Line(high, 32, LineKind.Range));
        if (hasOutOfBand)
        {
            prefixes.Add((byte)bits.ReadBits(prefixBits));
            lines.Add(new Line(0, 0, LineKind.OutOfBand));
        }

        return new Jbig2HuffmanTable(CollectionsMarshal.AsSpan(prefixes), CollectionsMarshal.AsSpan(lines), hasOutOfBand);
    }

    // The table whose value is the index of a prefix length, for the symbol identifiers and their run codes. The caller
    // has charged a step for each length.
    public static Jbig2HuffmanTable FromPrefixLengths(ReadOnlySpan<byte> prefixLengths, Jbig2Work work)
    {
        work.Charge(Units);
        return new(prefixLengths, [], hasOutOfBand: false);
    }

    // Lines in the order B.2 gives them.
    public static Jbig2HuffmanTable FromLines(ReadOnlySpan<(byte Prefix, byte Range, int Low)> source, bool hasOutOfBand)
    {
        var prefixes = new byte[source.Length];
        var lines = new Line[source.Length];
        int lower = source.Length - (hasOutOfBand ? 3 : 2);
        for (int i = 0; i < source.Length; i++)
        {
            prefixes[i] = source[i].Prefix;
            LineKind kind =
                i == lower ? LineKind.LowerRange
                : hasOutOfBand && i == source.Length - 1 ? LineKind.OutOfBand
                : LineKind.Range;
            lines[i] = new Line(source[i].Low, source[i].Range, kind);
        }

        return new Jbig2HuffmanTable(prefixes, lines, hasOutOfBand);
    }

    // B.4. False for the out-of-band value.
    public bool TryRead(ref Jbig2BitReader bits, out int value)
    {
        (int index, byte length) = _quick[bits.Peek(QuickBits)];
        if (length != 0)
        {
            bits.Skip(length);
        }
        else
        {
            index = ReadPrefix(ref bits);
        }

        Line line = _lines[index];
        if (line.Kind == LineKind.OutOfBand)
        {
            value = 0;
            return false;
        }

        uint offset = bits.ReadBits(line.RangeLength);
        long result = line.Kind == LineKind.LowerRange ? line.Low - offset : line.Low + offset;
        if (result != (int)result)
        {
            throw new MalformedFileException($"A JBIG2 Huffman value is {result}, past what T.88 codes.");
        }

        value = (int)result;
        return true;
    }

    // A value that cannot be out of band.
    public int ReadValue(ref Jbig2BitReader bits) =>
        TryRead(ref bits, out int value)
            ? value
            : throw new MalformedFileException("A JBIG2 Huffman value is out of band where none may be.");

    // One bit at a time until the bits are a code.
    private int ReadPrefix(ref Jbig2BitReader bits)
    {
        ulong code = 0;
        for (int length = 1; length <= _longest; length++)
        {
            code = (code << 1) | bits.ReadBits(1);
            if (code > uint.MaxValue)
            {
                break;
            }

            if (code >= _firstCode[length] && code - _firstCode[length] < (uint)_count[length])
            {
                return _firstLine[length] + (int)(code - _firstCode[length]);
            }
        }

        throw new MalformedFileException("JBIG2 Huffman data holds a code its table does not have.");
    }

    private readonly record struct Line(long Low, byte RangeLength, LineKind Kind);
}
