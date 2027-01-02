// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/jpeg/dec_jpeg_data_writer.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.JpegXl.Jpeg;

// WriteJpeg: the original file rebuilt from its JPEGData, SOI then each marker of MarkerOrder (SerializeSection), the
// scans entropy-coded with the original's Huffman tables, reset points, extra zero runs and padding bits
// (DoEncodeScan). Any inconsistency libjxl reports as a serialization error is MalformedFileException. The output is
// one buffer, charged to the budget as it grows, so the caller writes nothing until the file is complete.
internal sealed class JxlJpegWriter
{
    private static readonly byte[] ScanPosition = InvertNaturalOrder();

    private readonly JxlJpegData _jpeg;
    private readonly JxlDecodeBudget _budget;
    private readonly CancellationToken _cancellationToken;
    private readonly HuffmanCodeTable[] _dcTables = [new(), new(), new(), new()];
    private readonly HuffmanCodeTable[] _acTables = [new(), new(), new(), new()];
    private readonly CodingState _coding = new();
    private readonly ulong[]?[] _positions = new ulong[]?[4];
    private byte[] _output = [];
    private int _length;
    private long _nextBytesCheck = JxlCheckpoints.JpegBytesInterval;
    private int _dhtIndex;
    private int _dqtIndex;
    private int _appIndex;
    private int _comIndex;
    private int _dataIndex;
    private int _scanIndex;
    private int _padPosition;
    private bool _seenDri;
    private bool _progressive;

    // JpegBitWriter: up to 64 bits buffered most significant first; PutBits is how many are still free.
    private ulong _putBuffer;
    private int _putBits;
    private bool _healthy;

    private JxlJpegWriter(JxlJpegData jpeg, JxlDecodeBudget budget, CancellationToken cancellationToken)
    {
        _jpeg = jpeg;
        _budget = budget;
        _cancellationToken = cancellationToken;
    }

    // The file's bytes, and how many of them the returned array holds.
    public static (byte[] Bytes, int Length) Write(JxlJpegData jpeg, JxlDecodeBudget budget, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jpeg);
        ArgumentNullException.ThrowIfNull(budget);
        var writer = new JxlJpegWriter(jpeg, budget, cancellationToken);
        writer.WriteAll();
        return (writer._output, writer._length);
    }

    private static byte[] InvertNaturalOrder()
    {
        var positions = new byte[64];
        for (int k = 0; k < positions.Length; k++)
        {
            positions[JxlJpegData.NaturalOrder[k]] = (byte)k;
        }

        return positions;
    }

    private static MalformedFileException Failure(string what) => new($"The JPEG XL jbrd box cannot be serialised: {what}.");

    // The blocks every scan walks, charged before the first byte as one byte each: a scan can write almost nothing per
    // block (an EOB run), so the output's growth does not bound the up to 16384 scans' work, and libjxl does not
    // bound it at all.
    internal static long ScanWork(JxlJpegData jpeg)
    {
        long work = 0;
        foreach (var scan in jpeg.Scans)
        {
            var (perRow, rows) = jpeg.McuSize(scan);
            long blocksPerMcu = 1;
            if (scan.Components.Length > 1)
            {
                blocksPerMcu = 0;
                foreach (var info in scan.Components)
                {
                    var component = jpeg.Components[info.ComponentIndex];
                    blocksPerMcu += (long)component.HSampFactor * component.VSampFactor;
                }
            }

            work += (long)perRow * rows * blocksPerMcu;
        }

        return work;
    }

    // WriteJpegInternal.
    private void WriteAll()
    {
        if (_jpeg.MarkerOrder.Length == 0)
        {
            throw Failure("it lists no marker");
        }

        _budget.Charge(ScanWork(_jpeg), "jbrd scans");
        Emit([0xFF, 0xD8]);
        foreach (byte marker in _jpeg.MarkerOrder)
        {
            JxlCheckpoints.Check(JxlCheckpoint.JpegMarker, marker, _cancellationToken);
            SerializeSection(marker);
        }

        if (_padPosition != _jpeg.PaddingBits.Length)
        {
            throw Failure("it holds more padding bits than the scans use");
        }
    }

    private void SerializeSection(byte marker)
    {
        switch (marker)
        {
            case 0xC0 or 0xC1 or 0xC2 or 0xC9 or 0xCA:
                EncodeSof(marker);
                break;
            case 0xC4:
                EncodeDht();
                break;
            case >= 0xD0 and <= 0xD7:
                Emit([0xFF, marker]);
                break;
            case 0xD9:
                Emit([0xFF, 0xD9]);
                Emit(_jpeg.TailData);
                break;
            case 0xDA:
                EncodeScan();
                break;
            case 0xDB:
                EncodeDqt();
                break;
            case 0xDD:
                _seenDri = true;
                Emit([0xFF, 0xDD, 0, 4, (byte)(_jpeg.RestartInterval >> 8), (byte)_jpeg.RestartInterval]);
                break;
            case >= 0xE0 and <= 0xEF:
                if (_appIndex >= _jpeg.AppData.Length)
                {
                    throw Failure("an APP marker has no segment");
                }

                Emit([0xFF]);
                Emit(_jpeg.AppData[_appIndex++]);
                break;
            case 0xFE:
                if (_comIndex >= _jpeg.ComData.Length)
                {
                    throw Failure("a COM marker has no segment");
                }

                Emit([0xFF]);
                Emit(_jpeg.ComData[_comIndex++]);
                break;
            case 0xFF:
                if (_dataIndex >= _jpeg.InterMarkerData.Length)
                {
                    throw Failure("data between markers is missing");
                }

                Emit(_jpeg.InterMarkerData[_dataIndex++]);
                break;
            default:
                throw Failure($"it lists the marker 0x{marker:X2}");
        }
    }

    private void EncodeSof(byte marker)
    {
        if (marker <= 0xC2)
        {
            _progressive = marker == 0xC2;
        }

        int count = _jpeg.Components.Length;
        int length = 8 + (3 * count);
        Span<byte> data = Reserve(length + 2);
        int pos = 0;
        data[pos++] = 0xFF;
        data[pos++] = marker;
        data[pos++] = (byte)(length >> 8);
        data[pos++] = (byte)length;
        data[pos++] = 8;
        data[pos++] = (byte)(_jpeg.Height >> 8);
        data[pos++] = (byte)_jpeg.Height;
        data[pos++] = (byte)(_jpeg.Width >> 8);
        data[pos++] = (byte)_jpeg.Width;
        data[pos++] = (byte)count;
        foreach (var component in _jpeg.Components)
        {
            data[pos++] = (byte)component.Id;
            data[pos++] = (byte)((component.HSampFactor << 4) | component.VSampFactor);
            if (component.QuantIndex >= _jpeg.Quant.Length)
            {
                throw Failure("a component's quantisation table does not exist");
            }

            data[pos++] = (byte)_jpeg.Quant[component.QuantIndex].Index;
        }

        _length += pos;
    }

    private void EncodeDht()
    {
        var codes = _jpeg.HuffmanCodes;
        int length = 2;
        for (int i = _dhtIndex; i < codes.Length; i++)
        {
            length += JxlJpegData.HuffmanMaxBitLength;
            foreach (uint count in codes[i].Counts)
            {
                length += (int)count;
            }

            if (codes[i].IsLast)
            {
                break;
            }
        }

        Span<byte> data = Reserve(length + 2);
        int pos = 0;
        data[pos++] = 0xFF;
        data[pos++] = 0xC4;
        data[pos++] = (byte)(length >> 8);
        data[pos++] = (byte)length;
        while (true)
        {
            if (_dhtIndex >= codes.Length)
            {
                throw Failure("a DHT marker has no table");
            }

            var huff = codes[_dhtIndex++];
            int index = huff.SlotId;
            var table = (index & 0x10) != 0 ? _acTables[index - 0x10] : _dcTables[index];
            table.Build(huff);
            int total = 0;
            int maxLength = 0;
            for (int i = 0; i < huff.Counts.Length; i++)
            {
                if (huff.Counts[i] != 0)
                {
                    maxLength = i;
                }

                total += (int)huff.Counts[i];
            }

            total--;
            data[pos++] = (byte)huff.SlotId;
            for (int i = 1; i <= JxlJpegData.HuffmanMaxBitLength; i++)
            {
                data[pos++] = (byte)(i == maxLength ? huff.Counts[i] - 1 : huff.Counts[i]);
            }

            for (int i = 0; i < total; i++)
            {
                data[pos++] = (byte)huff.Values[i];
            }

            if (huff.IsLast)
            {
                break;
            }
        }

        _length += pos;
    }

    private void EncodeDqt()
    {
        var quant = _jpeg.Quant;
        int length = 2;
        for (int i = _dqtIndex; i < quant.Length; i++)
        {
            length += 1 + ((quant[i].Precision != 0 ? 2 : 1) * 64);
            if (quant[i].IsLast)
            {
                break;
            }
        }

        Span<byte> data = Reserve(length + 2);
        int pos = 0;
        data[pos++] = 0xFF;
        data[pos++] = 0xDB;
        data[pos++] = (byte)(length >> 8);
        data[pos++] = (byte)length;
        while (true)
        {
            if (_dqtIndex >= quant.Length)
            {
                throw Failure("a DQT marker has no table");
            }

            var table = quant[_dqtIndex++];
            data[pos++] = (byte)((table.Precision << 4) + table.Index);
            for (int i = 0; i < 64; i++)
            {
                int value = table.Values[JxlJpegData.NaturalOrder[i]];
                if (table.Precision != 0)
                {
                    data[pos++] = (byte)(value >> 8);
                }

                data[pos++] = (byte)value;
            }

            if (table.IsLast)
            {
                break;
            }
        }

        _length += pos;
    }

    private void EncodeSos(JxlJpegScanInfo scan)
    {
        int count = scan.Components.Length;
        int length = 6 + (2 * count);
        Span<byte> data = Reserve(length + 2);
        int pos = 0;
        data[pos++] = 0xFF;
        data[pos++] = 0xDA;
        data[pos++] = (byte)(length >> 8);
        data[pos++] = (byte)length;
        data[pos++] = (byte)count;
        foreach (var component in scan.Components)
        {
            data[pos++] = (byte)_jpeg.Components[component.ComponentIndex].Id;
            data[pos++] = (byte)((component.DcTable << 4) + component.AcTable);
        }

        data[pos++] = (byte)scan.Ss;
        data[pos++] = (byte)scan.Se;
        data[pos++] = (byte)((scan.Ah << 4) | scan.Al);
        _length += pos;
    }

    // EncodeScan and DoEncodeScan: a sequential scan (any scan of a sequential file, and a progressive scan of the whole
    // band without approximation), a progressive first scan, or a refinement scan.
    private void EncodeScan()
    {
        if (_scanIndex >= _jpeg.Scans.Length)
        {
            throw Failure("an SOS marker has no scan");
        }

        var scan = _jpeg.Scans[_scanIndex];
        int al = _progressive ? (int)scan.Al : 0;
        int ah = _progressive ? (int)scan.Ah : 0;
        int ss = _progressive ? (int)scan.Ss : 0;
        int se = _progressive ? (int)scan.Se : 63;
        int mode =
            !_progressive || (ah == 0 && al == 0 && ss == 0 && se == 63) ? 0
            : ah == 0 ? 1
            : 2;
        int restartInterval = _seenDri ? (int)_jpeg.RestartInterval : 0;

        EncodeSos(scan);
        _putBuffer = 0;
        _putBits = 64;
        _healthy = true;
        _coding.Reset();
        int restartsToGo = restartInterval;
        int nextRestartMarker = 0;
        int blockScanIndex = 0;
        int extraZeroRunsPos = 0;
        int nextExtraZeroRunIndex = NextExtraZeroRun(scan, extraZeroRunsPos);
        int nextResetPointPos = 0;
        int nextResetPoint = NextResetPoint(scan, ref nextResetPointPos);
        Span<short> lastDc = stackalloc short[4];
        lastDc.Clear();

        bool interleaved = scan.Components.Length > 1;
        var (mcusPerRow, mcuRows) = _jpeg.McuSize(scan);
        bool wantAc = ss != 0 || se != 0;
        bool wantDc = ss == 0;
        ulong[]?[] positions = PositionsFor(scan);
        for (int mcuY = 0; mcuY < mcuRows; mcuY++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.JpegMcuRow, mcuY, _cancellationToken);
            for (int mcuX = 0; mcuX < mcusPerRow; mcuX++)
            {
                if (restartInterval > 0 && restartsToGo == 0)
                {
                    Flush();
                    JumpToByteBoundary();
                    Reserve(2);
                    _output[_length++] = 0xFF;
                    _output[_length++] = (byte)(0xD0 + nextRestartMarker);
                    nextRestartMarker = (nextRestartMarker + 1) & 7;
                    restartsToGo = restartInterval;
                    lastDc.Clear();
                }

                foreach (var info in scan.Components)
                {
                    var component = _jpeg.Components[info.ComponentIndex];
                    var dcTable = _dcTables[info.DcTable];
                    var acTable = _acTables[info.AcTable];
                    if ((wantDc && !dcTable.Initialized) || (wantAc && !acTable.Initialized))
                    {
                        throw Failure("a scan uses a Huffman table no DHT defined");
                    }

                    int blocksY = interleaved ? component.VSampFactor : 1;
                    int blocksX = interleaved ? component.HSampFactor : 1;
                    for (int iy = 0; iy < blocksY; iy++)
                    {
                        for (int ix = 0; ix < blocksX; ix++)
                        {
                            long blockY = ((long)mcuY * blocksY) + iy;
                            long blockX = ((long)mcuX * blocksX) + ix;
                            long blockIndex = (blockY * component.WidthInBlocks) + blockX;
                            if (blockScanIndex == nextResetPoint)
                            {
                                Flush();
                                nextResetPoint = NextResetPoint(scan, ref nextResetPointPos);
                            }

                            int zeroRuns = 0;
                            if (blockScanIndex == nextExtraZeroRunIndex)
                            {
                                zeroRuns = (int)scan.ExtraZeroRuns[extraZeroRunsPos].Count;
                                extraZeroRunsPos++;
                                nextExtraZeroRunIndex = NextExtraZeroRun(scan, extraZeroRunsPos);
                            }

                            if ((blockIndex + 1) * 64 > component.Coefficients.Length)
                            {
                                throw Failure("a scan reaches past its component's blocks");
                            }

                            var coefficients = component.Coefficients.AsSpan((int)blockIndex * 64, 64);
                            Reserve(512);
                            ulong nonZero = positions[info.ComponentIndex] is { } known
                                ? known[blockIndex] != 0
                                    ? known[blockIndex]
                                    : known[blockIndex] = NonZeroPositions(coefficients)
                                : NonZeroPositions(coefficients);
                            bool ok = mode switch
                            {
                                0 => EncodeBlockSequential(
                                    coefficients,
                                    nonZero,
                                    dcTable,
                                    acTable,
                                    zeroRuns,
                                    ref lastDc[(int)info.ComponentIndex]
                                ),
                                1 => EncodeBlockProgressive(
                                    coefficients,
                                    nonZero,
                                    dcTable,
                                    acTable,
                                    ss,
                                    se,
                                    al,
                                    zeroRuns,
                                    ref lastDc[(int)info.ComponentIndex]
                                ),
                                _ => EncodeRefinementBits(coefficients, nonZero, acTable, ss, se, al),
                            };
                            if (!ok)
                            {
                                throw Failure("a block's coefficients cannot be coded");
                            }

                            blockScanIndex++;
                        }
                    }
                }

                restartsToGo--;
            }
        }

        Flush();
        JumpToByteBoundary();
        _scanIndex++;
        if (!_healthy)
        {
            throw Failure("a scan codes a symbol its Huffman table lacks");
        }
    }

    private static int NextExtraZeroRun(JxlJpegScanInfo scan, int position) =>
        position < scan.ExtraZeroRuns.Length ? (int)scan.ExtraZeroRuns[position].BlockIndex : -1;

    private static int NextResetPoint(JxlJpegScanInfo scan, ref int position) =>
        position < scan.ResetPoints.Length ? (int)scan.ResetPoints[position++] : -1;

    // The non-zero positions of a progressive file's blocks, which its scans walk several times; 0 for one not looked at.
    private ulong[]?[] PositionsFor(JxlJpegScanInfo scan)
    {
        if (_progressive)
        {
            foreach (JxlJpegComponentScanInfo info in scan.Components)
            {
                if (_positions[info.ComponentIndex] is null)
                {
                    int blocks = _jpeg.Components[info.ComponentIndex].Coefficients.Length / 64;
                    _budget.Charge((long)blocks * sizeof(ulong), "rebuilt JPEG");
                    _positions[info.ComponentIndex] = new ulong[blocks];
                }
            }
        }

        return _positions;
    }

    // Bit k for a coefficient other than 0 at position k of the scan order. Four are looked at together, as most are 0.
    private static ulong NonZeroPositions(ReadOnlySpan<short> coeffs)
    {
        ulong positions = 0;
        ReadOnlySpan<ulong> fours = MemoryMarshal.Cast<short, ulong>(coeffs);
        for (int four = 0; four < fours.Length; four++)
        {
            if (fours[four] == 0)
            {
                continue;
            }

            for (int i = four * 4; i < (four + 1) * 4; i++)
            {
                positions |= coeffs[i] != 0 ? 1ul << ScanPosition[i] : 0;
            }
        }

        return positions;
    }

    private static ulong Band(int first, int last) => (ulong.MaxValue >> (63 - last)) & (ulong.MaxValue << first);

    private bool EncodeBlockSequential(
        ReadOnlySpan<short> coeffs,
        ulong nonZero,
        HuffmanCodeTable dcTable,
        HuffmanCodeTable acTable,
        int zeroRuns,
        ref short lastDc
    )
    {
        short litmus = 0;
        short temp2 = coeffs[0];
        short temp = (short)(temp2 - lastDc);
        lastDc = temp2;
        temp2 = (short)(temp >> 15);
        temp = (short)(temp + temp2);
        temp2 ^= temp;
        int dcBits = temp2 == 0 ? 0 : BitOperations.Log2((uint)temp2) + 1;
        WriteSymbol(dcBits, dcTable);
        if (dcBits != 0)
        {
            WriteBits(dcBits, (ulong)(temp & ((1u << dcBits) - 1)));
        }

        int last = 0;
        int r;
        for (ulong left = nonZero & ~1ul; left != 0; left &= left - 1)
        {
            int i = BitOperations.TrailingZeroCount(left);
            r = i - last - 1;
            last = i;
            temp = coeffs[JxlJpegData.NaturalOrder[i]];
            temp2 = (short)(temp >> 15);
            temp = (short)(temp + temp2);
            temp2 ^= temp;
            while (r > 15)
            {
                WriteSymbol(0xF0, acTable);
                r -= 16;
            }

            litmus |= temp2;
            int acBits = BitOperations.Log2((ushort)temp2) + 1;
            int symbol = (r << 4) + acBits;
            WriteSymbolBits(symbol, acTable, acBits, (ulong)(temp & ((1 << acBits) - 1)));
        }

        r = 63 - last;

        for (int i = 0; i < zeroRuns; i++)
        {
            WriteSymbol(0xF0, acTable);
            r -= 16;
        }

        if (r > 0)
        {
            WriteSymbol(0, acTable);
        }

        return litmus >= 0;
    }

    private bool EncodeBlockProgressive(
        ReadOnlySpan<short> coeffs,
        ulong nonZero,
        HuffmanCodeTable dcTable,
        HuffmanCodeTable acTable,
        int ss,
        int se,
        int al,
        int zeroRuns,
        ref short lastDc
    )
    {
        bool eobRunAllowed = ss > 0;
        short temp2;
        short temp;
        if (ss == 0)
        {
            temp2 = (short)(coeffs[0] >> al);
            temp = (short)(temp2 - lastDc);
            lastDc = temp2;
            temp2 = temp;
            if (temp < 0)
            {
                temp = (short)-temp;
                if (temp < 0)
                {
                    return false;
                }

                temp2--;
            }

            int bits = temp == 0 ? 0 : BitOperations.Log2((uint)temp) + 1;
            WriteSymbol(bits, dcTable);
            if (bits != 0)
            {
                WriteBits(bits, (ulong)(temp2 & ((1 << bits) - 1)));
            }

            ss++;
        }

        if (ss > se)
        {
            return true;
        }

        int r;
        int last = ss - 1;
        for (ulong left = nonZero & Band(ss, se); left != 0; left &= left - 1)
        {
            int k = BitOperations.TrailingZeroCount(left);
            temp = coeffs[JxlJpegData.NaturalOrder[k]];
            if (temp < 0)
            {
                temp = (short)-temp;
                if (temp < 0)
                {
                    return false;
                }

                temp >>= al;
                temp2 = (short)~temp;
            }
            else
            {
                temp >>= al;
                temp2 = temp;
            }

            if (temp == 0)
            {
                continue;
            }

            r = k - last - 1;
            last = k;
            Flush();
            while (r > 15)
            {
                WriteSymbol(0xF0, acTable);
                r -= 16;
            }

            int bits = BitOperations.Log2((uint)temp) + 1;
            WriteSymbolBits((r << 4) + bits, acTable, bits, (ulong)(temp2 & ((1 << bits) - 1)));
        }

        r = se - last;
        if (zeroRuns > 0)
        {
            Flush();
            for (int i = 0; i < zeroRuns; i++)
            {
                WriteSymbol(0xF0, acTable);
                r -= 16;
            }
        }

        if (r > 0)
        {
            BufferEndOfBand(acTable, 0, 0);
            if (!eobRunAllowed)
            {
                Flush();
            }
        }

        return true;
    }

    private bool EncodeRefinementBits(ReadOnlySpan<short> coeffs, ulong nonZero, HuffmanCodeTable acTable, int ss, int se, int al)
    {
        bool eobRunAllowed = ss > 0;
        if (ss == 0)
        {
            // The next bit of the DC.
            WriteBits(1, (ulong)((coeffs[0] >> al) & 1));
            ss++;
        }

        if (ss > se)
        {
            return true;
        }

        // Bit k of each for the coefficient at k: one that becomes 1 in this scan, one that was coded before, and the next
        // bit of the latter.
        ulong ones = 0;
        ulong coded = 0;
        ulong nextBits = 0;
        for (ulong left = nonZero & Band(ss, se); left != 0; left &= left - 1)
        {
            int k = BitOperations.TrailingZeroCount(left);
            int abs = Math.Abs((int)coeffs[JxlJpegData.NaturalOrder[k]]);
            if (abs > short.MaxValue)
            {
                return false;
            }

            int value = abs >> al;
            ones |= (value == 1 ? 1ul : 0) << k;
            coded |= (value > 1 ? 1ul : 0) << k;
            nextBits |= (value > 1 ? (ulong)(value & 1) : 0) << k;
        }

        int next = ss;
        int count = 0;
        ulong pending = 0;
        for (; ones != 0; ones &= ones - 1)
        {
            int k = BitOperations.TrailingZeroCount(ones);
            ulong before = coded & (1ul << k) - 1;
            coded ^= before;
            int r = k - next - BitOperations.PopCount(before);
            if (r <= 15)
            {
                Gather(before, nextBits, ref pending, ref count);
            }
            else
            {
                // A run of 16 zeros is written at the first coefficient past it, with the bits of those it passed.
                r = 0;
                for (ulong stop = before | (1ul << k); stop != 0; stop &= stop - 1)
                {
                    int at = BitOperations.TrailingZeroCount(stop);
                    r += at - next;
                    next = at + 1;
                    for (; r > 15; r -= 16)
                    {
                        Flush();
                        WriteSymbol(0xF0, acTable);
                        WriteBits(count, pending);
                        count = 0;
                        pending = 0;
                    }

                    if (at < k)
                    {
                        Gather(1ul << at, nextBits, ref pending, ref count);
                    }
                }
            }

            Flush();
            int newNonZeroBit = coeffs[JxlJpegData.NaturalOrder[k]] < 0 ? 0 : 1;
            WriteSymbolBits((r << 4) + 1, acTable, 1, (ulong)newNonZeroBit);
            WriteBits(count, pending);
            count = 0;
            pending = 0;
            next = k + 1;
        }

        int zeros = se + 1 - next - BitOperations.PopCount(coded);
        Gather(coded, nextBits, ref pending, ref count);
        if (zeros > 0 || count != 0)
        {
            BufferEndOfBand(acTable, pending, count);
            if (!eobRunAllowed)
            {
                Flush();
            }
        }

        return true;
    }

    // The bits of values at positions, appended to pending in the scan's order.
    private static void Gather(ulong positions, ulong values, ref ulong pending, ref int count)
    {
        count += BitOperations.PopCount(positions);
        for (; positions != 0; positions &= positions - 1)
        {
            pending = (pending << 1) | ((values >> BitOperations.TrailingZeroCount(positions)) & 1);
        }
    }

    // Flush: the buffered end-of-band run, then the refinement bits buffered with it.
    private void Flush()
    {
        var s = _coding;
        if (s.EobRun == 0 && s.RefinementBitCount == 0)
        {
            return;
        }

        if (s.EobRun > 0)
        {
            int bits = BitOperations.Log2((uint)s.EobRun);
            WriteSymbol(bits << 4, s.CurrentAcTable!);
            if (bits > 0)
            {
                WriteBits(bits, (ulong)(s.EobRun & ((1 << bits) - 1)));
            }

            s.EobRun = 0;
        }

        int words = s.RefinementBitCount >> 4;
        for (int i = 0; i < words; i++)
        {
            Reserve(16);
            WriteBits(16, s.RefinementBits[i]);
        }

        int tail = s.RefinementBitCount & 0xF;
        if (tail != 0)
        {
            Reserve(16);
            WriteBits(tail, s.RefinementBits[^1]);
        }

        s.RefinementBits.Clear();
        s.RefinementBitCount = 0;
    }

    // BufferEndOfBand: one more block in the end-of-band run, with its refinement bits packed into 16-bit words.
    private void BufferEndOfBand(HuffmanCodeTable acTable, ulong bits, int count)
    {
        var s = _coding;
        if (s.EobRun == 0)
        {
            s.CurrentAcTable = acTable;
        }

        s.EobRun++;
        if (count != 0)
        {
            int tail = s.RefinementBitCount & 0xF;
            if (tail != 0)
            {
                int stuffCount = Math.Min(16 - tail, count);
                ushort stuff = (ushort)((bits >> (count - stuffCount)) & ((1u << stuffCount) - 1));
                s.RefinementBits[^1] = (ushort)((s.RefinementBits[^1] << stuffCount) | stuff);
                count -= stuffCount;
                s.RefinementBitCount += stuffCount;
            }

            while (count >= 16)
            {
                s.RefinementBits.Add((ushort)(bits >> (count - 16)));
                count -= 16;
                s.RefinementBitCount += 16;
            }

            if (count != 0)
            {
                s.RefinementBits.Add((ushort)(bits & ((1u << count) - 1)));
                s.RefinementBitCount += count;
            }
        }

        if (s.EobRun == 0x7FFF)
        {
            Flush();
        }
    }

    private void WriteSymbol(int symbol, HuffmanCodeTable table) => WriteSymbolBits(symbol, table, 0, 0);

    private void WriteSymbolBits(int symbol, HuffmanCodeTable table, int bits, ulong value)
    {
        uint entry = table.Entries[symbol];
        WriteBits(bits + (int)(entry & 0xFF), value | ((ulong)(entry >> 8) << bits));
    }

    // WriteBits: a code longer than 64 bits (a symbol the table lacks) leaves the writer unhealthy.
    private void WriteBits(int count, ulong bits)
    {
        _putBits -= count;
        if (_putBits < 0)
        {
            if (count > 64)
            {
                _putBits += count;
                _healthy = false;
            }
            else
            {
                DischargeBitBuffer(bits);
            }
        }
        else
        {
            _putBuffer |= bits << _putBits;
        }
    }

    // DischargeBitBuffer: the full 64 bits out, a zero byte stuffed after each 0xFF.
    private void DischargeBitBuffer(ulong bits)
    {
        _putBuffer |= bits >> -_putBits;
        Span<byte> room = Reserve(16);
        if (HasFullByte(_putBuffer))
        {
            for (int shift = 56; shift >= 0; shift -= 8)
            {
                EmitStuffedByte((byte)(_putBuffer >> shift));
            }
        }
        else
        {
            BinaryPrimitives.WriteUInt64BigEndian(room, _putBuffer);
            _length += sizeof(ulong);
        }

        _putBits += 64;
        _putBuffer = bits << _putBits;
    }

    // Whether one of the eight bytes is 0xFF, or may be: a borrow can also mark the byte 0xFE above one.
    private static bool HasFullByte(ulong bytes) => ((~bytes - 0x0101010101010101) & bytes & 0x8080808080808080) != 0;

    private void EmitStuffedByte(byte value)
    {
        _output[_length++] = value;
        if (value == 0xFF)
        {
            _output[_length++] = 0;
        }
    }

    // JumpToByteBoundary: the buffered bits out, the last byte filled with the original's padding bits, or ones.
    private void JumpToByteBoundary()
    {
        int count = _putBits & 7;
        int pattern = 0;
        // libjxl takes the padding bits through padding_bits.data(), which is null for none: no bits pad with ones.
        if (_jpeg.PaddingBits.Length == 0)
        {
            pattern = (1 << count) - 1;
        }
        else
        {
            var padding = _jpeg.PaddingBits;
            int dangling = 0;
            while (count-- > 0)
            {
                pattern <<= 1;
                if (_padPosition >= padding.Length)
                {
                    throw Failure("the scans need more padding bits than it holds");
                }

                int bit = padding[_padPosition++];
                dangling |= bit;
                pattern |= bit;
            }

            if ((dangling & ~1) != 0)
            {
                throw Failure("a padding bit is neither 0 nor 1");
            }
        }

        Reserve(16);
        while (_putBits <= 56)
        {
            EmitStuffedByte((byte)(_putBuffer >> 56));
            _putBuffer <<= 8;
            _putBits += 8;
        }

        if (_putBits < 64)
        {
            int padMask = 0xFF >> (64 - _putBits);
            EmitStuffedByte((byte)(((int)(_putBuffer >> 56) & ~padMask) | pattern));
        }

        _putBuffer = 0;
        _putBits = 64;
    }

    private void Emit(ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(Reserve(bytes.Length));
        _length += bytes.Length;
    }

    // Room for count more bytes after the output's end, the growth charged to the budget.
    private Span<byte> Reserve(int count)
    {
        long needed = (long)_length + count;

        // D11: a check per 64 KiB written, so one MCU row of a wide scan or a large segment stops too.
        if (needed > _nextBytesCheck)
        {
            JxlCheckpoints.Check(JxlCheckpoint.JpegBytes, _length, _cancellationToken);
            _nextBytesCheck = needed + JxlCheckpoints.JpegBytesInterval;
        }

        if (needed > _output.Length)
        {
            long grown = Math.Max(needed, Math.Max(4096L, (long)_output.Length * 2));
            if (grown > Array.MaxLength)
            {
                grown = needed;
            }

            if (grown > Array.MaxLength)
            {
                throw new LimitExceededException("The JPEG XL jbrd box rebuilds a JPEG of more than 2 GiB.");
            }

            _budget.Charge(grown - _output.Length, "rebuilt JPEG");
            var next = new byte[grown];
            _output.AsSpan(0, _length).CopyTo(next);
            _output = next;
        }

        return _output.AsSpan(_length, count);
    }

    // HuffmanCodeTable: each symbol's code length in the low 8 bits (127 for a symbol the table lacks), its code above.
    private sealed class HuffmanCodeTable
    {
        public uint[] Entries { get; } = new uint[256];

        public bool Initialized { get; private set; }

        // InitDepths(127) and BuildHuffmanCodeTable: canonical codes from the counts, the sentinel symbol left out.
        public void Build(JxlJpegHuffmanCode huff)
        {
            foreach (ref uint entry in Entries.AsSpan())
            {
                entry = (entry & ~0xFFu) | 127;
            }

            Span<int> size = stackalloc int[JxlJpegData.HuffmanAlphabetSize + 1];
            Span<int> codes = stackalloc int[JxlJpegData.HuffmanAlphabetSize];
            int p = 0;
            for (int length = 1; length <= JxlJpegData.HuffmanMaxBitLength; length++)
            {
                int count = (int)huff.Counts[length];
                if (p + count > JxlJpegData.HuffmanAlphabetSize + 1)
                {
                    throw Failure("a Huffman table has too many codes");
                }

                while (count-- > 0)
                {
                    size[p++] = length;
                }
            }

            if (p != 0)
            {
                int lastP = p - 1;
                size[lastP] = 0;
                int code = 0;
                int si = size[0];
                p = 0;
                while (size[p] != 0)
                {
                    while (size[p] == si)
                    {
                        codes[p++] = code;
                        code++;
                    }

                    code <<= 1;
                    si++;
                }

                for (p = 0; p < lastP; p++)
                {
                    int symbol = (int)huff.Values[p];
                    Entries[symbol] = ((uint)(ushort)codes[p] << 8) | (uint)size[p];
                }
            }

            Initialized = true;
        }
    }

    // DCTCodingState: the end-of-band run and the refinement bits buffered with it.
    private sealed class CodingState
    {
        public int EobRun { get; set; }

        public HuffmanCodeTable? CurrentAcTable { get; set; }

        public List<ushort> RefinementBits { get; } = new(64);

        public int RefinementBitCount { get; set; }

        public void Reset()
        {
            EobRun = 0;
            CurrentAcTable = null;
            RefinementBits.Clear();
            RefinementBitCount = 0;
        }
    }
}
