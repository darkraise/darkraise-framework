// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/jpeg/enc_jpeg_data_reader.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Jpeg;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Jpeg;

// ReadJpeg: SOI, then segments, scans and the bytes between them up to EOI, and what follows it. A method that returns a
// string gives the reason a valid file cannot be carried, or null; damage throws. What JPEGData::VisitFields and the
// decoder's own ranges could not hold is refused here, so that every record read can be written and rebuilt.
internal sealed class JxlJpegParser
{
    private const int MaxMarkers = 16384;
    private const int MaxBytesBetweenMarkers = 65535;
    private const int MaxTailSize = 4260096;
    private const int MaxQuantTables = 3;
    private const int MaxHuffmanCodes = 89;

    // A code of 256 symbols of one length leaves no room for the sentinel in the box's 8-bit count.
    private const int MaxCodesOfOneLength = 255;
    private const int MaxSamplingFactor = 2;

    // What the decoder keeps of a DC coefficient when it rebuilds the JPEG.
    private const int MaxDc = 2047;

    // The least buffer JxlJpegWriter starts with.
    private const int LeastRebuiltBytes = 4096;

    private readonly ReadOnlyMemory<byte> _input;
    private readonly DecodeLimits _limits;
    private readonly JxlDecodeBudget _budget;
    private readonly JxlJpegScanReader _scans;
    private readonly CancellationToken _cancellationToken;
    private readonly JxlJpegData _jpeg = new();
    private readonly List<byte> _markers = [];
    private readonly List<byte[]> _app = [];
    private readonly List<byte[]> _com = [];
    private readonly List<byte[]> _between = [];
    private readonly List<JxlJpegQuantTable> _quant = [];
    private readonly List<JxlJpegHuffmanCode> _codes = [];
    private readonly List<JxlJpegScanInfo> _scanInfos = [];

    // The quantisation table in force at each component's first scan.
    private readonly JxlJpegQuantTable?[] _tablesInForce = new JxlJpegQuantTable?[3];

    // The blocks of each component's own scans, and how many all the scans have walked.
    private long[] _blocks = [];
    private long _blockVisits;
    private int _position;
    private long _keptBytes;
    private bool _progressive;
    private bool _hasRestartInterval;

    private JxlJpegParser(ReadOnlyMemory<byte> input, DecodeLimits limits, CancellationToken cancellationToken)
    {
        _input = input;
        _limits = limits;
        _budget = new JxlDecodeBudget(limits);
        _scans = new JxlJpegScanReader(_budget, cancellationToken);
        _cancellationToken = cancellationToken;
    }

    public static string? Read(
        ReadOnlyMemory<byte> jpeg,
        DecodeLimits limits,
        out JxlJpegData data,
        CancellationToken cancellationToken
    )
    {
        var parser = new JxlJpegParser(jpeg, limits, cancellationToken);
        data = parser._jpeg;
        return parser.ReadMarkers() ?? parser.Finish();
    }

    private static MalformedFileException Malformed(string message) => new(message);

    private string? ReadMarkers()
    {
        var data = _input.Span;
        if (data.Length < 2 || data[0] != 0xFF || data[1] != 0xD8)
        {
            throw Malformed("The JPEG does not start with an SOI marker.");
        }

        _position = 2;
        byte marker;
        do
        {
            JxlCheckpoints.Check(JxlCheckpoint.JpegMarker, _markers.Count, _cancellationToken);
            if (UnsupportedFrame(data) is { } unsupported)
            {
                return unsupported;
            }

            int skipped = BytesBeforeMarker(data);
            if (skipped > MaxBytesBetweenMarkers)
            {
                return $"it has more than {MaxBytesBetweenMarkers} bytes between two markers";
            }

            if (skipped > 0)
            {
                Keep(skipped);
                _between.Add(data.Slice(_position, skipped).ToArray());
                _markers.Add(0xFF);
                _position += skipped;
            }

            marker = data[_position + 1];
            _position += 2;
            if (ReadSegment(marker) is { } reason)
            {
                return reason;
            }

            _markers.Add(marker);
            if (_markers.Count > MaxMarkers)
            {
                return $"it has more than {MaxMarkers} markers";
            }
        } while (marker != 0xD9);

        return null;
    }

    // FindNextMarker: how many bytes stand before the next marker a carried JPEG may have. Other codes, fill bytes among
    // them, count as data between markers.
    private int BytesBeforeMarker(ReadOnlySpan<byte> data)
    {
        for (int skipped = 0; ; skipped++)
        {
            if (skipped > MaxBytesBetweenMarkers)
            {
                return skipped;
            }

            int at = _position + skipped;
            if (at + 1 >= data.Length)
            {
                throw Malformed($"The JPEG ends at {data.Length} without an EOI marker.");
            }

            if (data[at] == 0xFF && IsCarriedMarker(data[at + 1]))
            {
                return skipped;
            }
        }
    }

    private static bool IsCarriedMarker(byte code) =>
        code
            is 0xC0
                or 0xC1
                or 0xC2
                or 0xC4
                or >= 0xD0
                and <= 0xD7
                or 0xD9
                or 0xDA
                or 0xDB
                or 0xDD
                or >= 0xE0
                and <= 0xEF
                or 0xFE;

    // The coding of a frame JPEG XL does not carry, when no frame was read and its marker comes next, or next but for fill
    // bytes and arithmetic conditioning (DAC), which a Huffman JPEG may hold too.
    private string? UnsupportedFrame(ReadOnlySpan<byte> data)
    {
        if (_jpeg.Components.Length != 0)
        {
            return null;
        }

        int at = _position;
        while (at + 3 < data.Length && at - _position < MaxBytesBetweenMarkers && data[at] == 0xFF)
        {
            if (data[at + 1] == 0xCC)
            {
                at += 2 + BinaryPrimitives.ReadUInt16BigEndian(data[(at + 2)..]);
            }
            else if (data[at + 1] == 0xFF)
            {
                at++;
            }
            else
            {
                break;
            }
        }

        if (at + 1 >= data.Length || data[at] != 0xFF)
        {
            return null;
        }

        return data[at + 1] switch
        {
            0xC3 => "it is lossless",
            >= 0xC5 and <= 0xC7 or >= 0xCD and <= 0xCF or 0xDE => "it is hierarchical",
            >= 0xC9 and <= 0xCB => "it is arithmetic coded",
            _ => null,
        };
    }

    private string? ReadSegment(byte marker)
    {
        switch (marker)
        {
            case 0xC0 or 0xC1 or 0xC2:
                return ReadFrame(marker);
            case 0xC4:
                return ReadHuffmanCodes();
            case >= 0xD0 and <= 0xD7 or 0xD9:
                return null;
            case 0xDA:
                return ReadScan();
            case 0xDB:
                return ReadQuantTables();
            case 0xDD:
                return ReadRestartInterval();
            default:
                int start = _position - 1;
                Payload("an APP or COM");
                Keep(_position - start);
                (marker == 0xFE ? _com : _app).Add(_input.Span[start.._position].ToArray());
                return null;
        }
    }

    // The segment's bytes after its length.
    private ReadOnlySpan<byte> Payload(string name)
    {
        var data = _input.Span;
        if (data.Length - _position < 2)
        {
            throw Malformed($"The JPEG ends in {name} segment's length.");
        }

        int length = BinaryPrimitives.ReadUInt16BigEndian(data[_position..]);
        if (length < 2 || length > data.Length - _position)
        {
            throw Malformed($"The JPEG has {name} segment of {length} bytes at {_position}, of {data.Length} in all.");
        }

        var payload = data.Slice(_position + 2, length - 2);
        _position += length;
        return payload;
    }

    private void Keep(long bytes)
    {
        _keptBytes += bytes;
        if (_keptBytes > _limits.MaxMetadataBytes)
        {
            throw new ImageLimitExceededException(
                $"The JPEG holds {_keptBytes} bytes of segments and other data to keep; the limit is {_limits.MaxMetadataBytes}."
            );
        }
    }

    // ProcessSOF.
    private string? ReadFrame(byte marker)
    {
        if (_jpeg.Components.Length != 0)
        {
            throw Malformed("The JPEG has a second SOF segment.");
        }

        var payload = Payload("an SOF");
        if (payload.Length < 6 || payload.Length != 6 + (3 * payload[5]))
        {
            throw Malformed($"The JPEG's SOF segment holds {payload.Length} bytes.");
        }

        int precision = payload[0];
        if (precision == 12 && marker != 0xC0)
        {
            return "it has 12 bits per sample";
        }

        if (precision != 8)
        {
            throw Malformed($"The JPEG has {precision} bits per sample.");
        }

        int height = BinaryPrimitives.ReadUInt16BigEndian(payload[1..]);
        int width = BinaryPrimitives.ReadUInt16BigEndian(payload[3..]);
        int count = payload[5];
        if (width == 0 || count == 0)
        {
            throw Malformed($"The JPEG is {width} pixels wide and has {count} components.");
        }

        if (height == 0)
        {
            return "it states its height after the first scan";
        }

        if (count is not (1 or 3))
        {
            return $"it has {count} components";
        }

        _limits.CheckImage(width, height);
        var components = new JxlJpegComponent[count];
        int maxH = 1;
        int maxV = 1;
        for (int i = 0; i < count; i++)
        {
            var fields = payload[(6 + (3 * i))..];
            var component = new JxlJpegComponent
            {
                Id = fields[0],
                HSampFactor = fields[1] >> 4,
                VSampFactor = fields[1] & 0xF,
                QuantIndex = fields[2],
            };
            if (component.HSampFactor is < 1 or > 4 || component.VSampFactor is < 1 or > 4)
            {
                throw Malformed($"The JPEG has the sampling factors {component.HSampFactor}x{component.VSampFactor}.");
            }

            for (int other = 0; other < i; other++)
            {
                if (components[other].Id == component.Id)
                {
                    throw Malformed($"The JPEG has two components of the id {component.Id}.");
                }
            }

            components[i] = component;
            maxH = Math.Max(maxH, component.HSampFactor);
            maxV = Math.Max(maxV, component.VSampFactor);
        }

        if (maxH > MaxSamplingFactor || maxV > MaxSamplingFactor)
        {
            return $"it has a sampling factor of {Math.Max(maxH, maxV)}";
        }

        _jpeg.Width = width;
        _jpeg.Height = height;
        _jpeg.Components = components;
        _progressive = marker == 0xC2;
        int mcuColumns = DivCeil(width, maxH * 8);
        int mcuRows = DivCeil(height, maxV * 8);
        foreach (var component in components)
        {
            component.WidthInBlocks = mcuColumns * component.HSampFactor;
            component.HeightInBlocks = mcuRows * component.VSampFactor;
        }

        _blocks = Array.ConvertAll(
            components,
            component =>
                (long)DivCeil(width * component.HSampFactor, maxH * 8) * DivCeil(height * component.VSampFactor, maxV * 8)
        );

        // Everything the size asks for, before any of it is allocated: a JPEG of a few bytes may state a large one.
        _budget.Charge(JxlJpegFrame.Bytes(components), "JPEG frame");
        foreach (var component in components)
        {
            long coefficients = (long)component.WidthInBlocks * component.HeightInBlocks * 64;
            if (coefficients > Array.MaxLength)
            {
                throw new ImageLimitExceededException($"A JPEG component has {coefficients} coefficients.");
            }

            component.Coefficients = AllocationHook.Allocate<short>(coefficients);
        }

        return null;
    }

    // ProcessDHT, the table of each code included.
    private string? ReadHuffmanCodes()
    {
        var payload = Payload("a DHT");
        if (payload.IsEmpty)
        {
            throw Malformed("The JPEG has an empty DHT segment.");
        }

        Span<bool> seen = stackalloc bool[JxlJpegData.HuffmanAlphabetSize];
        while (!payload.IsEmpty)
        {
            if (payload.Length < 1 + JxlJpegData.HuffmanMaxBitLength)
            {
                throw Malformed("The JPEG ends a DHT segment inside a table.");
            }

            int slot = payload[0];
            if ((slot & ~0x13) != 0)
            {
                throw Malformed($"The JPEG defines the Huffman table 0x{slot:X2}.");
            }

            bool ac = (slot & 0x10) != 0;
            var code = new JxlJpegHuffmanCode { SlotId = slot };
            int symbols = 0;
            int space = 1 << JxlJpegData.HuffmanMaxBitLength;
            int longest = 1;
            for (int length = 1; length <= JxlJpegData.HuffmanMaxBitLength; length++)
            {
                int count = payload[length];
                if (count != 0)
                {
                    longest = length;
                }

                code.Counts[length] = (uint)count;
                symbols += count;
                space -= count << (JxlJpegData.HuffmanMaxBitLength - length);
            }

            payload = payload[(1 + JxlJpegData.HuffmanMaxBitLength)..];
            if (space < 0 || symbols > JxlJpegData.HuffmanAlphabetSize || symbols > payload.Length)
            {
                throw Malformed(
                    $"The JPEG has a Huffman table of {symbols} symbols that its lengths or its segment cannot hold."
                );
            }

            seen.Clear();
            for (int i = 0; i < symbols; i++)
            {
                int symbol = payload[i];
                if (seen[symbol] || (!ac && symbol >= JxlJpegData.DcAlphabetSize))
                {
                    return "a Huffman table gives a symbol two codes, or a DC table one past 11";
                }

                seen[symbol] = true;
                code.Values[i] = (uint)symbol;
            }

            payload = payload[symbols..];

            // The sentinel takes the code of all ones, which no table may use.
            code.Counts[longest]++;
            code.Values[symbols] = JxlJpegData.HuffmanAlphabetSize;
            space -= 1 << (JxlJpegData.HuffmanMaxBitLength - longest);
            if (space < 0 || code.Counts[longest] > MaxCodesOfOneLength)
            {
                return "a Huffman table uses the code of all ones";
            }

            code.IsLast = payload.IsEmpty;
            _codes.Add(code);
            if (_codes.Count > MaxHuffmanCodes)
            {
                return $"it has more than {MaxHuffmanCodes} Huffman tables";
            }

            _scans.Define(code);
        }

        return null;
    }

    // ProcessDQT.
    private string? ReadQuantTables()
    {
        var payload = Payload("a DQT");
        if (payload.IsEmpty)
        {
            throw Malformed("The JPEG has an empty DQT segment.");
        }

        while (!payload.IsEmpty)
        {
            int precision = payload[0] >> 4;
            int index = payload[0] & 0xF;
            int size = 1 + (64 * (precision + 1));
            if (precision > 1 || index > 3 || payload.Length < size)
            {
                throw Malformed(
                    $"The JPEG has {payload.Length} bytes for the quantisation table {index} of precision {precision}."
                );
            }

            if (_quant.Count == MaxQuantTables)
            {
                return $"it has more than {MaxQuantTables} quantisation tables";
            }

            var table = new JxlJpegQuantTable { Precision = (uint)precision, Index = (uint)index };
            for (int i = 0; i < 64; i++)
            {
                int value = precision == 0 ? payload[1 + i] : BinaryPrimitives.ReadUInt16BigEndian(payload[(1 + (2 * i))..]);
                if (value == 0)
                {
                    throw Malformed($"The JPEG's quantisation table {index} holds a zero.");
                }

                table.Values[JxlJpegData.NaturalOrder[i]] = value;
            }

            payload = payload[size..];
            table.IsLast = payload.IsEmpty;
            _quant.Add(table);
        }

        return null;
    }

    // ProcessDRI.
    private string? ReadRestartInterval()
    {
        var payload = Payload("a DRI");
        if (payload.Length != 2)
        {
            throw Malformed($"The JPEG's DRI segment holds {payload.Length} bytes.");
        }

        // The box holds one interval for every DRI segment.
        uint interval = BinaryPrimitives.ReadUInt16BigEndian(payload);
        if (_hasRestartInterval && interval != _jpeg.RestartInterval)
        {
            return "it changes its restart interval";
        }

        _hasRestartInterval = true;
        _jpeg.RestartInterval = interval;
        return null;
    }

    // ProcessSOS and ProcessScan.
    private string? ReadScan()
    {
        var payload = Payload("an SOS");
        var components = _jpeg.Components;
        if (payload.IsEmpty || payload.Length != 4 + (2 * payload[0]) || payload[0] < 1 || payload[0] > components.Length)
        {
            throw Malformed($"The JPEG has an SOS segment of {payload.Length} bytes that no scan of its frame can have.");
        }

        if (_scanInfos.Count >= _limits.MaxScans)
        {
            throw new ImageLimitExceededException($"The JPEG has more than {_limits.MaxScans} scans, the limit.");
        }

        int count = payload[0];
        var scan = new JxlJpegScanInfo { Components = new JxlJpegComponentScanInfo[count] };
        var last = payload[(1 + (2 * count))..];
        scan.Ss = last[0];
        scan.Se = last[1];
        scan.Ah = (uint)(last[2] >> 4);
        scan.Al = (uint)(last[2] & 0xF);
        if (scan.Se > 63 || scan.Ss > scan.Se)
        {
            throw Malformed($"The JPEG has a scan of the coefficients {scan.Ss} to {scan.Se}.");
        }

        for (int i = 0; i < count; i++)
        {
            int id = payload[1 + (2 * i)];
            int index = Array.FindIndex(components, component => component.Id == id);
            int tables = payload[2 + (2 * i)];
            if (index < 0 || (tables & ~0x33) != 0)
            {
                throw Malformed($"The JPEG has a scan of the component {id} with the tables 0x{tables:X2}.");
            }

            for (int other = 0; other < i; other++)
            {
                if (scan.Components[other].ComponentIndex == index)
                {
                    throw Malformed($"The JPEG has a scan with the component {id} twice.");
                }
            }

            scan.Components[i] = new JxlJpegComponentScanInfo((uint)index, (uint)(tables >> 4), (uint)(tables & 0xF));
            _blockVisits += _blocks[index];
            _tablesInForce[index] ??= _quant.FindLast(table => table.Index == components[index].QuantIndex);
        }

        // The JPEG decoder's bound: a scan of end-of-band runs walks every block for a few bytes of the file.
        long frameBlocks = _blocks.Sum();
        if (_blockVisits > JpegDecoder.MaxBlockVisitsPerBlock * frameBlocks)
        {
            throw new ImageLimitExceededException(
                $"The JPEG's scans make {_blockVisits} block visits, over {JpegDecoder.MaxBlockVisitsPerBlock} for each of its {frameBlocks} blocks."
            );
        }

        _scanInfos.Add(scan);
        return _scans.Read(_input.Span, _jpeg, scan, _progressive, ref _position);
    }

    private string? Finish()
    {
        if (_jpeg.Components.Length == 0)
        {
            throw Malformed("The JPEG has no SOF segment.");
        }

        if (_codes.Count == 0)
        {
            throw Malformed("The JPEG has no Huffman table.");
        }

        if (_codes.Count == 1)
        {
            return "it has a single Huffman table";
        }

        int tail = _input.Length - _position;
        if (tail > MaxTailSize)
        {
            return $"it has {tail} bytes after its end, more than {MaxTailSize}";
        }

        if (AssignQuantTables() is { } quantReason)
        {
            return quantReason;
        }

        long tokens = 0;
        foreach (var component in _jpeg.Components)
        {
            var coefficients = component.Coefficients;
            for (int i = 0; i < coefficients.Length; i += 64)
            {
                if (coefficients[i] is < -MaxDc or > MaxDc)
                {
                    return $"it has the DC coefficient {coefficients[i]}, past {MaxDc}";
                }

                tokens += JxlJpegFrame.Tokens(coefficients.AsSpan(i, 64));
            }
        }

        Keep(tail);
        _jpeg.TailData = _input.Span[_position..].ToArray();
        _jpeg.MarkerOrder = [.. _markers];
        _jpeg.AppData = [.. _app];
        _jpeg.ComData = [.. _com];
        _jpeg.InterMarkerData = [.. _between];
        _jpeg.Quant = [.. _quant];
        _jpeg.HuffmanCodes = [.. _codes];
        _jpeg.Scans = [.. _scanInfos];
        _scans.TakePadding(_jpeg);
        ChargeTheRest(tokens);
        return JxlJpegSegments.Classify(_jpeg);
    }

    // What a recompression holds beside the frame ReadFrame charged, or TryReconstructJpeg charges on the way back, so that
    // a JPEG taken under some limits comes back under them: the coefficients' tokens, the bytes kept, in the box and as
    // read from it, and the JPEG rebuilt in a buffer that doubles.
    private void ChargeTheRest(long tokens)
    {
        long rebuilt = Math.Max(LeastRebuiltBytes, 2L * _input.Length);
        _budget.Charge(
            JxlJpegFrame.FixedBytes
                + (tokens * Unsafe.SizeOf<JxlToken>())
                + (2 * _keptBytes)
                + rebuilt
                + JxlJpegWriter.ScanWork(_jpeg),
            "JPEG recompression"
        );
    }

    // FixupIndexes, then VisitFields' rule for the tables no component uses. libjxl takes the first table of an index, which
    // is not the one a JPEG decoder uses when the index is defined again before the component's first scan.
    private string? AssignQuantTables()
    {
        uint used = 0;
        for (int i = 0; i < _jpeg.Components.Length; i++)
        {
            var component = _jpeg.Components[i];
            var table =
                _tablesInForce[i]
                ?? _quant.Find(table => table.Index == component.QuantIndex)
                ?? throw Malformed($"The JPEG does not define the quantisation table {component.QuantIndex} a component uses.");
            int position = _quant.FindIndex(other =>
                other.Index == table.Index && other.Values.AsSpan().SequenceEqual(table.Values)
            );
            component.QuantIndex = (uint)position;
            used |= 1u << position;
        }

        for (int i = 0; i < _quant.Count; i++)
        {
            if ((used & (1u << i)) == 0 && (i == 0 || !_quant[i].Values.AsSpan().SequenceEqual(_quant[i - 1].Values)))
            {
                return "it has a quantisation table no component uses";
            }
        }

        return null;
    }

    private static int DivCeil(int value, int divisor) => (value + divisor - 1) / divisor;
}
