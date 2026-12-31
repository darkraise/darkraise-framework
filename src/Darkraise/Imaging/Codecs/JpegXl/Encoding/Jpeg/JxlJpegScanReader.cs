// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/jpeg/enc_jpeg_data_reader.cc, enc_jpeg_huffman_decode.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Jpeg;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Jpeg;

// ProcessScan: the entropy-coded data of a JPEG's scans into its coefficients, with what only a byte-exact copy needs:
// where the original encoder broke its end-of-band runs, its needless zero runs and its padding bits.
internal sealed class JxlJpegScanReader(JxlDecodeBudget budget, CancellationToken cancellationToken)
{
    // The highest Al libjxl takes.
    private const int MaxAl = 10;

    // The counts the box's fields hold.
    private const int MaxRunRecords = 20 + 65535;
    private const int MaxPaddingBits = (1 << 24) - 1;

    private const int InvalidSymbol = JxlJpegData.HuffmanAlphabetSize;

    private readonly HuffmanTable?[] _dcTables = new HuffmanTable?[JxlJpegData.MaxHuffmanTables];
    private readonly HuffmanTable?[] _acTables = new HuffmanTable?[JxlJpegData.MaxHuffmanTables];

    // The bits sent of each component's coefficients: scan_progression.
    private readonly ushort[] _sent = new ushort[3 * 64];
    private readonly List<byte> _padding = [];
    private long _onesBeforePadding;

    private enum BlockResult
    {
        Read,

        // An end-of-band run ended and another one started at the next block's first coefficient.
        RunBroken,

        // A refinement scan with a zero run that reaches the end of the band.
        TrailingZeroRun,
    }

    public void Define(JxlJpegHuffmanCode code)
    {
        var tables = (code.SlotId & 0x10) != 0 ? _acTables : _dcTables;
        tables[code.SlotId & 0xF] = new HuffmanTable(code);
    }

    // The padding bits of every scan, in order. All ones is what an encoder writes by default, and then none are kept.
    public void TakePadding(JxlJpegData jpeg)
    {
        jpeg.HasZeroPaddingBit = _padding.Count != 0;
        jpeg.PaddingBits = [.. _padding];
    }

    // One scan, whose data starts at position; position then stands after it. The reason it cannot be carried, or null.
    public string? Read(ReadOnlySpan<byte> data, JxlJpegData jpeg, JxlJpegScanInfo scan, bool progressive, ref int position)
    {
        int al = progressive ? (int)scan.Al : 0;
        int ah = progressive ? (int)scan.Ah : 0;
        int ss = progressive ? (int)scan.Ss : 0;
        int se = progressive ? (int)scan.Se : 63;
        MarkSent(scan, ss, se, ah, al);
        if (al > MaxAl)
        {
            return $"it sends its coefficients from bit {al}";
        }

        int count = scan.Components.Length;
        bool interleaved = count > 1;
        var (columns, rows) = jpeg.McuSize(scan);
        var dcTables = new HuffmanTable[count];
        var acTables = new HuffmanTable[count];
        for (int i = 0; i < count; i++)
        {
            dcTables[i] = Table(_dcTables, (int)scan.Components[i].DcTable, ss == 0);
            acTables[i] = Table(_acTables, (int)scan.Components[i].AcTable, se > 0);
        }

        var resetPoints = new List<uint>();
        var zeroRuns = new List<(uint, uint)>();
        Span<int> lastDc = stackalloc int[3];
        lastDc.Clear();
        var bits = new BitReader(data, position);
        int toRestart = (int)jpeg.RestartInterval;
        int nextRestart = 0;
        int eobRun = -1;
        uint blockIndex = 0;
        for (int row = 0; row < rows; row++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.JpegMcuRow, row, cancellationToken);
            if (bits.IsPastEnd)
            {
                throw Ended();
            }

            for (int column = 0; column < columns; column++)
            {
                if (jpeg.RestartInterval > 0)
                {
                    if (toRestart == 0)
                    {
                        if (eobRun > 0)
                        {
                            throw RunTooLong();
                        }

                        if (Restart(data, ref bits, ref nextRestart) is { } restartReason)
                        {
                            return restartReason;
                        }

                        toRestart = (int)jpeg.RestartInterval;
                        lastDc.Clear();
                        eobRun = -1;
                    }

                    toRestart--;
                }

                for (int i = 0; i < count; i++)
                {
                    int index = (int)scan.Components[i].ComponentIndex;
                    var component = jpeg.Components[index];
                    int height = interleaved ? component.VSampFactor : 1;
                    int width = interleaved ? component.HSampFactor : 1;
                    for (int y = 0; y < height; y++)
                    {
                        for (int x = 0; x < width; x++, blockIndex++)
                        {
                            int block = (((row * height) + y) * component.WidthInBlocks) + (column * width) + x;
                            var coefficients = component.Coefficients.AsSpan(block * 64, 64);
                            uint extraZeroRuns = 0;
                            var result =
                                ah == 0
                                    ? ReadBlock(
                                        ref bits,
                                        dcTables[i],
                                        acTables[i],
                                        ss,
                                        se,
                                        al,
                                        ref eobRun,
                                        ref lastDc[index],
                                        ref extraZeroRuns,
                                        coefficients
                                    )
                                    : RefineBlock(ref bits, acTables[i], ss, se, al, ref eobRun, coefficients);
                            if (result == BlockResult.TrailingZeroRun)
                            {
                                return "a refinement scan has a zero run that ends its band";
                            }

                            if (result == BlockResult.RunBroken)
                            {
                                budget.Charge(sizeof(uint), "JPEG reset points");
                                resetPoints.Add(blockIndex);
                                if (resetPoints.Count > MaxRunRecords)
                                {
                                    return TooManyBreaks();
                                }
                            }

                            if (extraZeroRuns > 0)
                            {
                                budget.Charge(2 * sizeof(uint), "JPEG zero runs");
                                zeroRuns.Add((blockIndex, extraZeroRuns));
                                if (zeroRuns.Count > MaxRunRecords)
                                {
                                    return TooManyBreaks();
                                }
                            }
                        }
                    }
                }
            }
        }

        if (eobRun > 0)
        {
            throw RunTooLong();
        }

        scan.ResetPoints = [.. resetPoints];
        scan.ExtraZeroRuns = [.. zeroRuns];
        return Finish(ref bits, out position);
    }

    private static MalformedFileException Ended() => new("The JPEG ends or has a marker inside a scan.");

    private static MalformedFileException RunTooLong() => new("The JPEG has an end-of-band run past the end of its scan.");

    private static string TooManyBreaks() => $"a scan breaks its runs more than {MaxRunRecords} times";

    private static MalformedFileException BadSymbol(int symbol, int position) =>
        new($"The JPEG has the Huffman symbol 0x{symbol:X2} at the coefficient {position}, where it means nothing.");

    private static HuffmanTable Table(HuffmanTable?[] tables, int index, bool needed) =>
        tables[index]
        ?? (
            needed
                ? throw new MalformedFileException($"The JPEG has a scan with the undefined Huffman table {index}.")
                : HuffmanTable.Empty
        );

    // A scan may send bits no scan has sent, and may not add to coefficients that already have finer ones.
    private void MarkSent(JxlJpegScanInfo scan, int ss, int se, int ah, int al)
    {
        ushort bits = (ushort)(ah == 0 ? 0xFFFF << al : 1 << al);
        int finer = (1 << al) - 1;
        foreach (var info in scan.Components)
        {
            foreach (ref ushort sent in _sent.AsSpan(((int)info.ComponentIndex * 64) + ss, se - ss + 1))
            {
                if ((sent & (bits | finer)) != 0)
                {
                    throw new MalformedFileException(
                        "The JPEG sends the same bits of a coefficient twice, or in the wrong order."
                    );
                }

                sent |= bits;
            }
        }
    }

    // ProcessRestart: the scan's data up to a marker that must be the next RST.
    private string? Restart(ReadOnlySpan<byte> data, ref BitReader bits, ref int nextRestart)
    {
        if (Finish(ref bits, out int position) is { } reason)
        {
            return reason;
        }

        int marker = position;
        while (marker + 2 < data.Length && data[marker] == 0xFF && data[marker + 1] == 0xFF)
        {
            marker++;
        }

        if (marker + 2 > data.Length || data[marker] != 0xFF || data[marker + 1] != 0xD0 + nextRestart)
        {
            throw new MalformedFileException($"The JPEG has no restart marker {nextRestart} at {position}.");
        }

        if (marker != position)
        {
            return "it has fill bytes before a restart marker";
        }

        bits.Reset(position + 2);
        nextRestart = (nextRestart + 1) & 7;
        return null;
    }

    // FinishStream: the padding bits of the last byte, and where the bytes not read start.
    private string? Finish(ref BitReader bits, out int position)
    {
        int count = bits.Finish(out uint padding, out position);
        if (count < 0)
        {
            throw Ended();
        }

        bool ones = padding == (1u << count) - 1;
        if (_padding.Count == 0 && ones)
        {
            _onesBeforePadding += count;
            return null;
        }

        if (_padding.Count == 0)
        {
            if (_onesBeforePadding > MaxPaddingBits)
            {
                return TooMuchPadding();
            }

            budget.Charge(_onesBeforePadding, "JPEG padding bits");
            _padding.AddRange(Enumerable.Repeat((byte)1, (int)_onesBeforePadding));
        }

        budget.Charge(count, "JPEG padding bits");
        for (int i = count - 1; i >= 0; i--)
        {
            _padding.Add((byte)((padding >> i) & 1));
        }

        return _padding.Count > MaxPaddingBits ? TooMuchPadding() : null;

        static string TooMuchPadding() => $"it has more than {MaxPaddingBits} padding bits";
    }

    // DecodeDCTBlock.
    private static BlockResult ReadBlock(
        ref BitReader bits,
        HuffmanTable dcTable,
        HuffmanTable acTable,
        int ss,
        int se,
        int al,
        ref int eobRun,
        ref int lastDc,
        ref uint extraZeroRuns,
        Span<short> coefficients
    )
    {
        bool runsAllowed = ss > 0;
        if (ss == 0)
        {
            int size = bits.ReadSymbol(dcTable);
            if (size >= JxlJpegData.DcAlphabetSize)
            {
                throw BadSymbol(size, 0);
            }

            int dc = lastDc + (size == 0 ? 0 : Extend(bits.ReadBits(size), size));
            int value = dc << al;
            if (value != (short)value)
            {
                throw new MalformedFileException($"The JPEG has the DC coefficient {value}.");
            }

            coefficients[0] = (short)value;
            lastDc = dc;
            ss = 1;
        }

        if (ss > se)
        {
            return BlockResult.Read;
        }

        if (eobRun > 0)
        {
            eobRun--;
            return BlockResult.Read;
        }

        var result = BlockResult.Read;
        uint zeroRuns = 0;
        for (int k = ss; k <= se; k++)
        {
            int symbol = bits.ReadSymbol(acTable);
            if (symbol >= InvalidSymbol)
            {
                throw BadSymbol(symbol, k);
            }

            int run = symbol >> 4;
            int size = symbol & 15;
            if (size > 0)
            {
                k += run;
                if (k > se || size + al >= JxlJpegData.DcAlphabetSize)
                {
                    throw BadSymbol(symbol, k);
                }

                coefficients[JxlJpegData.NaturalOrder[k]] = (short)(Extend(bits.ReadBits(size), size) << al);
                zeroRuns = 0;
            }
            else if (run == 15)
            {
                k += 15;
                zeroRuns++;
            }
            else
            {
                if (runsAllowed && k == ss && eobRun == 0)
                {
                    result = BlockResult.RunBroken;
                }

                eobRun = EndOfBand(ref bits, symbol, runsAllowed, k);
                break;
            }
        }

        extraZeroRuns = zeroRuns;
        eobRun--;
        return result;
    }

    // RefineDCTBlock.
    private static BlockResult RefineBlock(
        ref BitReader bits,
        HuffmanTable acTable,
        int ss,
        int se,
        int al,
        ref int eobRun,
        Span<short> coefficients
    )
    {
        int one = 1 << al;
        bool runsAllowed = ss > 0;
        if (ss == 0)
        {
            coefficients[0] |= (short)(bits.ReadBits(1) << al);
            ss = 1;
        }

        if (ss > se)
        {
            return BlockResult.Read;
        }

        var result = BlockResult.Read;
        bool inZeroRun = false;
        int k = ss;
        if (eobRun <= 0)
        {
            for (; k <= se; k++)
            {
                int symbol = bits.ReadSymbol(acTable);
                int run = symbol >> 4;
                int value = symbol & 15;
                if (symbol >= InvalidSymbol || value > 1)
                {
                    throw BadSymbol(symbol, k);
                }

                if (value != 0)
                {
                    value = bits.ReadBits(1) != 0 ? one : -one;
                    inZeroRun = false;
                }
                else if (run != 15)
                {
                    if (runsAllowed && k == ss && eobRun == 0)
                    {
                        result = BlockResult.RunBroken;
                    }

                    eobRun = EndOfBand(ref bits, symbol, runsAllowed, k);
                    break;
                }
                else
                {
                    inZeroRun = true;
                }

                do
                {
                    ref short coefficient = ref coefficients[JxlJpegData.NaturalOrder[k]];
                    if (coefficient != 0)
                    {
                        Refine(ref bits, ref coefficient, one);
                    }
                    else if (--run < 0)
                    {
                        break;
                    }

                    k++;
                } while (k <= se);

                if (value != 0)
                {
                    if (k > se)
                    {
                        throw BadSymbol(symbol, k);
                    }

                    coefficients[JxlJpegData.NaturalOrder[k]] = (short)value;
                }
            }
        }

        if (inZeroRun)
        {
            return BlockResult.TrailingZeroRun;
        }

        if (eobRun > 0)
        {
            for (; k <= se; k++)
            {
                ref short coefficient = ref coefficients[JxlJpegData.NaturalOrder[k]];
                if (coefficient != 0)
                {
                    Refine(ref bits, ref coefficient, one);
                }
            }
        }

        eobRun--;
        return result;
    }

    // The blocks an EOBn symbol ends, this one included.
    private static int EndOfBand(ref BitReader bits, int symbol, bool runsAllowed, int k)
    {
        int size = symbol >> 4;
        if (size == 0)
        {
            return 1;
        }

        return runsAllowed ? (1 << size) + bits.ReadBits(size) : throw BadSymbol(symbol, k);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Refine(ref BitReader bits, ref short coefficient, int one)
    {
        if (bits.ReadBits(1) != 0 && (coefficient & one) == 0)
        {
            coefficient += (short)(coefficient >= 0 ? one : -one);
        }
    }

    // HuffExtend.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Extend(int value, int size) => value >= 1 << (size - 1) ? value : value - (1 << size) + 1;

    // BuildJpegHuffmanTable: a root of 8 bits, then the longer codes' own tables. An entry is a symbol or a table's offset,
    // above the bits it takes; a code no symbol has gives the invalid one.
    private sealed class HuffmanTable
    {
        public const int RootBits = 8;
        private const int Size = 1024;

        public HuffmanTable(JxlJpegHuffmanCode code)
        {
            Entries = new uint[Size];
            Array.Fill(Entries, (uint)InvalidSymbol << 8);
            Span<int> remaining = stackalloc int[JxlJpegData.HuffmanMaxBitLength + 1];
            for (int length = 1; length < remaining.Length; length++)
            {
                remaining[length] = (int)code.Counts[length];
            }

            int symbol = 0;
            int key = 0;
            for (int length = 1; length <= RootBits; length++)
            {
                for (int i = 0; i < remaining[length]; i++)
                {
                    int copies = 1 << (RootBits - length);
                    Entries.AsSpan(key, copies).Fill((code.Values[symbol++] << 8) | (uint)length);
                    key += copies;
                }
            }

            int start = 1 << RootBits;
            int used = 0;
            int size = 0;
            for (int length = RootBits + 1; length < remaining.Length; length++)
            {
                for (; remaining[length] > 0; remaining[length]--)
                {
                    if (used >= size)
                    {
                        start += size;
                        int bits = NextTableBits(remaining, length);
                        size = 1 << bits;
                        used = 0;
                        Entries[key++] = ((uint)start << 8) | (uint)(bits + RootBits);
                    }

                    int copies = size >> (length - RootBits);
                    Entries.AsSpan(start + used, copies).Fill((code.Values[symbol++] << 8) | (uint)(length - RootBits));
                    used += copies;
                }
            }
        }

        private HuffmanTable()
        {
            Entries = new uint[Size];
            Array.Fill(Entries, (uint)InvalidSymbol << 8);
        }

        public static HuffmanTable Empty { get; } = new();

        public uint[] Entries { get; }

        private static int NextTableBits(ReadOnlySpan<int> remaining, int length)
        {
            int left = 1 << (length - RootBits);
            while (length < JxlJpegData.HuffmanMaxBitLength)
            {
                left -= remaining[length];
                if (left <= 0)
                {
                    break;
                }

                length++;
                left <<= 1;
            }

            return length - RootBits;
        }
    }

    // BitReaderState: up to 64 bits of the scan, last read lowest, without the zero after a data byte FF. From the next
    // marker on it gives zeros, counted, so that a scan that needed them is known to be cut.
    private ref struct BitReader
    {
        private readonly ReadOnlySpan<byte> _data;
        private ulong _bits;
        private int _count;
        private int _position;
        private int _marker;
        private int _missing;

        public BitReader(ReadOnlySpan<byte> data, int position)
        {
            _data = data;
            Reset(position);
        }

        public readonly bool IsPastEnd => _missing > _count >> 3;

        public void Reset(int position)
        {
            _position = position;
            _marker = _data.Length - 2;
            _bits = 0;
            _count = 0;
            _missing = 0;
        }

        // count from 1 to 16.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ReadBits(int count)
        {
            Fill();
            _count -= count;
            return (int)(_bits >> _count) & ((1 << count) - 1);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ReadSymbol(HuffmanTable table)
        {
            Fill();
            uint[] entries = table.Entries;
            uint entry = entries[(int)(_bits >> (_count - HuffmanTable.RootBits)) & 0xFF];
            int length = (int)(entry & 0xFF);
            if (length > HuffmanTable.RootBits)
            {
                _count -= HuffmanTable.RootBits;
                length -= HuffmanTable.RootBits;
                entry = entries[(int)(entry >> 8) + ((int)(_bits >> (_count - length)) & ((1 << length) - 1))];
                length = (int)(entry & 0xFF);
            }

            _count -= length;
            return (int)(entry >> 8);
        }

        // The count of padding bits left in the last byte read, those bits, and the position of the first byte not read;
        // -1 when the data ended before what was read.
        public readonly int Finish(out uint padding, out int position)
        {
            int count = _count & 7;
            padding = (uint)(_bits >> (_count - count)) & ((1u << count) - 1);
            position = _position;
            int unread = (_count >> 3) - _missing;
            if (unread < 0)
            {
                return -1;
            }

            for (; unread > 0; unread--)
            {
                position--;
                if (_data[position] == 0 && _data[position - 1] == 0xFF)
                {
                    position--;
                }
            }

            return count;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Fill()
        {
            if (_count <= 16)
            {
                FillWindow();
            }
        }

        private void FillWindow()
        {
            if (_position <= _marker - 8)
            {
                ulong next = BinaryPrimitives.ReadUInt64BigEndian(_data[_position..]);
                if (((~next - 0x0101010101010101) & next & 0x8080808080808080) == 0)
                {
                    int bytes = (64 - _count) >> 3;
                    _bits = bytes == 8 ? next : (_bits << (8 * bytes)) | (next >> (64 - (8 * bytes)));
                    _position += bytes;
                    _count += 8 * bytes;
                    return;
                }
            }

            while (_count <= 56)
            {
                _bits = (_bits << 8) | NextByte();
                _count += 8;
            }
        }

        private byte NextByte()
        {
            if (_position < _marker)
            {
                byte value = _data[_position];
                if (value != 0xFF)
                {
                    _position++;
                    return value;
                }

                if (_data[_position + 1] == 0)
                {
                    _position += 2;
                    return value;
                }

                _marker = _position;
            }

            _missing++;
            return 0;
        }
    }
}
