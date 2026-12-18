// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/jpeg/jpeg_data.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.Jpeg;

// AppMarkerType: an APP segment the box describes by kind, its payload taken from the codestream's ICC profile or the
// container's Exif or xml box.
internal enum JxlAppMarkerType : uint
{
    Unknown = 0,
    Icc = 1,
    Exif = 2,
    Xmp = 3,
}

// JPEGQuantTable: one table's 64 values in natural order, its precision (0 for 8-bit), the index it had in its DQT
// segment and whether it ended that segment.
internal sealed class JxlJpegQuantTable
{
    public int[] Values { get; } = new int[64];

    public uint Precision { get; set; }

    public uint Index { get; set; }

    public bool IsLast { get; set; } = true;
}

// JPEGHuffmanCode: the count of codes of each length 0 to 16 and the symbols by length, the last one the sentinel 256;
// SlotId is the table's index, plus 0x10 for an AC table.
internal sealed class JxlJpegHuffmanCode
{
    public uint[] Counts { get; } = new uint[JxlJpegData.HuffmanMaxBitLength + 1];

    public uint[] Values { get; } = new uint[JxlJpegData.HuffmanAlphabetSize + 1];

    public int SlotId { get; set; }

    public bool IsLast { get; set; } = true;
}

// JPEGComponentScanInfo.
internal readonly record struct JxlJpegComponentScanInfo(uint ComponentIndex, uint DcTable, uint AcTable);

// JPEGScanInfo: the scan's spectral band and successive approximation, its components, and the block indexes where the
// original encoder flushed its end-of-band runs (ResetPoints) or wrote extra ZRL symbols (ExtraZeroRuns).
internal sealed class JxlJpegScanInfo
{
    public uint Ss { get; set; }

    public uint Se { get; set; }

    public uint Ah { get; set; }

    public uint Al { get; set; }

    public JxlJpegComponentScanInfo[] Components { get; set; } = [];

    public uint[] ResetPoints { get; set; } = [];

    public (uint BlockIndex, uint Count)[] ExtraZeroRuns { get; set; } = [];
}

// JPEGComponent: the frame fills the sizes, sampling factors and quantised coefficients (64 per block, natural order).
internal sealed class JxlJpegComponent
{
    public uint Id { get; set; }

    public int HSampFactor { get; set; } = 1;

    public int VSampFactor { get; set; } = 1;

    public uint QuantIndex { get; set; }

    public int WidthInBlocks { get; set; }

    public int HeightInBlocks { get; set; }

    public short[] Coefficients { get; set; } = [];
}

// JPEGData: a recompressed JPEG's layout as its jbrd box gives it (Read, which ports JPEGData::VisitFields when
// reading), the segments' contents dec_jpeg_data.cc inflates, and what the frame fills in. App and Com segments hold the
// marker byte and the two length bytes before the payload; MarkerOrder lists every marker after SOI, 0xFF standing for
// data between markers.
internal sealed class JxlJpegData
{
    public const int HuffmanMaxBitLength = 16;
    public const int HuffmanAlphabetSize = 256;
    public const int DcAlphabetSize = 12;
    public const int MaxHuffmanTables = 4;
    private const int MaxMarkers = 16384;

    // A block index past every block of an 8K x 8K JPEG of three components.
    private const uint MaxBlockIndex = 3u << 26;

    private static readonly JxlU32 Zero = JxlU32.Val(0);

    // kJPEGNaturalOrder, with the decoder's 16 guard entries.
    public static ReadOnlySpan<byte> NaturalOrder =>
        [
            0,
            1,
            8,
            16,
            9,
            2,
            3,
            10,
            17,
            24,
            32,
            25,
            18,
            11,
            4,
            5,
            12,
            19,
            26,
            33,
            40,
            48,
            41,
            34,
            27,
            20,
            13,
            6,
            7,
            14,
            21,
            28,
            35,
            42,
            49,
            56,
            57,
            50,
            43,
            36,
            29,
            22,
            15,
            23,
            30,
            37,
            44,
            51,
            58,
            59,
            52,
            45,
            38,
            31,
            39,
            46,
            53,
            60,
            61,
            54,
            47,
            55,
            62,
            63,
            63,
            63,
            63,
            63,
            63,
            63,
            63,
            63,
            63,
            63,
            63,
            63,
            63,
            63,
            63,
            63,
        ];

    public int Width { get; set; }

    public int Height { get; set; }

    public uint RestartInterval { get; private set; }

    public byte[][] AppData { get; private set; } = [];

    public JxlAppMarkerType[] AppMarkerTypes { get; private set; } = [];

    public byte[][] ComData { get; private set; } = [];

    public JxlJpegQuantTable[] Quant { get; private set; } = [];

    public JxlJpegHuffmanCode[] HuffmanCodes { get; private set; } = [];

    public JxlJpegComponent[] Components { get; private set; } = [];

    public JxlJpegScanInfo[] Scans { get; private set; } = [];

    public byte[] MarkerOrder { get; private set; } = [];

    // The sizes of the APP and COM segments (marker and length bytes included), of the data between markers and of the
    // data after EOI, read before dec_jpeg_data.cc allocates and fills their arrays.
    public uint[] AppSizes { get; private set; } = [];

    public uint[] ComSizes { get; private set; } = [];

    public uint[] InterMarkerSizes { get; private set; } = [];

    public uint TailSize { get; private set; }

    public byte[][] InterMarkerData { get; set; } = [];

    public byte[] TailData { get; set; } = [];

    public bool HasZeroPaddingBit { get; private set; }

    // One bit per byte, as libjxl keeps them.
    public byte[] PaddingBits { get; private set; } = [];

    // JPEGData::VisitFields for a reader: the box's bundle up to its padding bits. Segment contents are left for the
    // Brotli stream that follows.
    public static JxlJpegData Read(JxlBitReader reader, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var data = new JxlJpegData();
        var fields = JxlFields.Reading(reader);
        bool isGray = fields.Bool(false);
        int componentCount = isGray ? 1 : 3;

        var markers = new List<byte>();
        int numApp = 0,
            numCom = 0,
            numScans = 0,
            numInterMarker = 0;
        bool hasDri = false;
        byte marker;
        do
        {
            marker = (byte)(0xC0 + fields.Bits(6, 0));
            if ((marker & 0xF0) == 0xE0)
            {
                numApp++;
            }

            switch (marker)
            {
                case 0xFE:
                    numCom++;
                    break;
                case 0xDA:
                    numScans++;
                    break;
                case 0xFF:
                    numInterMarker++;
                    break;
                case 0xDD:
                    hasDri = true;
                    break;
            }

            markers.Add(marker);
            if ((markers.Count & 0xFFF) == 0)
            {
                JxlCheckpoints.Check(JxlCheckpoint.JpegMarker, markers.Count, cancellationToken);
            }

            if (markers.Count > MaxMarkers)
            {
                throw Malformed($"The JPEG XL jbrd box lists more than {MaxMarkers} markers.");
            }
        } while (marker != 0xD9);

        data.MarkerOrder = [.. markers];
        data.AppData = new byte[numApp][];
        data.AppMarkerTypes = new JxlAppMarkerType[numApp];
        data.ComData = new byte[numCom][];
        data.AppSizes = new uint[numApp];
        data.ComSizes = new uint[numCom];
        data.Scans = new JxlJpegScanInfo[numScans];
        for (int i = 0; i < numApp; i++)
        {
            uint type = fields.U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.BitsOffset(1, 2), JxlU32.BitsOffset(2, 4), 0);
            if (type > (uint)JxlAppMarkerType.Xmp)
            {
                throw Malformed($"The JPEG XL jbrd box has the unknown APP marker type {type}.");
            }

            data.AppMarkerTypes[i] = (JxlAppMarkerType)type;
            data.AppSizes[i] = SegmentSize(fields.Bits(16, 0) + 1);
        }

        for (int i = 0; i < numCom; i++)
        {
            data.ComSizes[i] = SegmentSize(fields.Bits(16, 0) + 1);
        }

        uint numQuant = fields.U32(JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(3), JxlU32.Val(4), 2);
        if (numQuant == 4)
        {
            throw Malformed("The JPEG XL jbrd box declares four quantisation tables.");
        }

        data.Quant = new JxlJpegQuantTable[numQuant];
        for (uint i = 0; i < numQuant; i++)
        {
            data.Quant[i] = new JxlJpegQuantTable
            {
                Precision = fields.Bits(1, 0),
                Index = fields.Bits(2, i),
                IsLast = fields.Bool(true),
            };
        }

        // JPEGComponentType: gray, YCbCr, RGB or custom ids.
        uint componentType = fields.Bits(2, 1);
        if (componentType == 0)
        {
            componentCount = 1;
        }
        else if (componentType != 3)
        {
            componentCount = 3;
        }
        else
        {
            componentCount = (int)fields.U32(JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(3), JxlU32.Val(4), 3);
            if (componentCount is not (1 or 3))
            {
                throw Malformed($"The JPEG XL jbrd box declares {componentCount} components.");
            }
        }

        data.Components = new JxlJpegComponent[componentCount];
        for (int i = 0; i < componentCount; i++)
        {
            data.Components[i] = new JxlJpegComponent();
        }

        switch (componentType)
        {
            case 3:
                foreach (var component in data.Components)
                {
                    component.Id = fields.Bits(8, 0);
                }

                break;
            case 0:
                data.Components[0].Id = 1;
                break;
            case 2:
                data.Components[0].Id = 'R';
                data.Components[1].Id = 'G';
                data.Components[2].Id = 'B';
                break;
            default:
                data.Components[0].Id = 1;
                data.Components[1].Id = 2;
                data.Components[2].Id = 3;
                break;
        }

        uint usedTables = 0;
        foreach (var component in data.Components)
        {
            component.QuantIndex = fields.Bits(2, 0);
            if (component.QuantIndex >= numQuant)
            {
                throw Malformed($"A JPEG XL jbrd component uses the quantisation table {component.QuantIndex} of {numQuant}.");
            }

            usedTables |= 1u << (int)component.QuantIndex;
        }

        // An unused table copies the previous one; its values are all still zero here.
        if ((usedTables & 1) == 0)
        {
            throw Malformed("The JPEG XL jbrd box leaves its first quantisation table unused.");
        }

        uint numHuffman = fields.U32(
            JxlU32.Val(4),
            JxlU32.BitsOffset(3, 2),
            JxlU32.BitsOffset(4, 10),
            JxlU32.BitsOffset(6, 26),
            4
        );
        data.HuffmanCodes = new JxlJpegHuffmanCode[numHuffman];
        for (int t = 0; t < numHuffman; t++)
        {
            data.HuffmanCodes[t] = ReadHuffmanCode(fields);
        }

        for (int s = 0; s < numScans; s++)
        {
            if ((s & 0xFFF) == 0xFFF)
            {
                JxlCheckpoints.Check(JxlCheckpoint.JpegMarker, s, cancellationToken);
            }

            var scan = new JxlJpegScanInfo();
            uint count = fields.U32(JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(3), JxlU32.Val(4), 1);
            if (count >= 4)
            {
                throw Malformed("A JPEG XL jbrd scan has four components.");
            }

            scan.Ss = fields.Bits(6, 0);
            scan.Se = fields.Bits(6, 63);
            scan.Al = fields.Bits(4, 0);
            scan.Ah = fields.Bits(4, 0);
            scan.Components = new JxlJpegComponentScanInfo[count];
            for (int i = 0; i < count; i++)
            {
                uint componentIndex = fields.Bits(2, 0);
                if (componentIndex >= componentCount)
                {
                    throw Malformed($"A JPEG XL jbrd scan names the component {componentIndex} of {componentCount}.");
                }

                uint ac = fields.Bits(2, 0);
                uint dc = fields.Bits(2, 0);
                scan.Components[i] = new JxlJpegComponentScanInfo(componentIndex, dc, ac);
            }

            // last_needed_pass, which libjxl reads and does not use.
            fields.U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.Val(2), JxlU32.BitsOffset(3, 3), 0);
            data.Scans[s] = scan;
        }

        // What follows is needed only for a bit-exact file.
        if (hasDri)
        {
            data.RestartInterval = fields.Bits(16, 0);
        }

        foreach (var scan in data.Scans)
        {
            uint resetCount = fields.U32(Zero, JxlU32.BitsOffset(2, 1), JxlU32.BitsOffset(4, 4), JxlU32.BitsOffset(16, 20), 0);
            // Each entry takes at least two bits, so the count cannot ask for more than the box holds.
            CheckEnoughBits(reader, 2L * resetCount);
            scan.ResetPoints = new uint[resetCount];
            long last = -1;
            for (int i = 0; i < resetCount; i++)
            {
                long index = BlockIndexDelta(fields) + last + 1;
                if (index >= MaxBlockIndex)
                {
                    throw Malformed($"A JPEG XL jbrd scan has the reset point {index}.");
                }

                scan.ResetPoints[i] = (uint)index;
                last = index;
            }

            uint runCount = fields.U32(Zero, JxlU32.BitsOffset(2, 1), JxlU32.BitsOffset(4, 4), JxlU32.BitsOffset(16, 20), 0);
            CheckEnoughBits(reader, 4L * runCount);
            scan.ExtraZeroRuns = new (uint, uint)[runCount];
            last = -1;
            for (int i = 0; i < runCount; i++)
            {
                uint runs = fields.U32(
                    JxlU32.Val(1),
                    JxlU32.BitsOffset(2, 2),
                    JxlU32.BitsOffset(4, 5),
                    JxlU32.BitsOffset(8, 20),
                    1
                );
                long index = BlockIndexDelta(fields) + last + 1;
                if (index > MaxBlockIndex)
                {
                    throw Malformed($"A JPEG XL jbrd scan has extra zero runs at block {index}.");
                }

                scan.ExtraZeroRuns[i] = ((uint)index, runs);
                last = index;
            }
        }

        data.InterMarkerSizes = new uint[numInterMarker];
        for (int i = 0; i < numInterMarker; i++)
        {
            data.InterMarkerSizes[i] = fields.Bits(16, 0);
        }

        data.TailSize = fields.U32(Zero, JxlU32.BitsOffset(8, 1), JxlU32.BitsOffset(16, 257), JxlU32.BitsOffset(22, 65793), 0);
        data.HasZeroPaddingBit = fields.Bool(false);
        if (data.HasZeroPaddingBit)
        {
            uint bits = fields.Bits(24, 0);
            CheckEnoughBits(reader, bits);
            data.PaddingBits = new byte[bits];
            for (int i = 0; i < bits; i++)
            {
                data.PaddingBits[i] = fields.Bool(false) ? (byte)1 : (byte)0;
            }
        }

        data.CheckTablesDefinedBeforeUse();
        return data;
    }

    // CalculateMcuSize: the scan's MCUs per row and rows; a scan of one component has an MCU of one block.
    public (int PerRow, int Rows) McuSize(JxlJpegScanInfo scan)
    {
        bool interleaved = scan.Components.Length > 1;
        var baseComponent = Components[scan.Components[0].ComponentIndex];
        int hGroup = interleaved ? 1 : baseComponent.HSampFactor;
        int vGroup = interleaved ? 1 : baseComponent.VSampFactor;
        int maxH = 1;
        int maxV = 1;
        foreach (var component in Components)
        {
            maxH = Math.Max(component.HSampFactor, maxH);
            maxV = Math.Max(component.VSampFactor, maxV);
        }

        return (DivCeil(Width * hGroup, 8 * maxH), DivCeil(Height * vGroup, 8 * maxV));
    }

    // SetJPEGDataFromICC: the profile split across the ICC segments in order, after each one's 17-byte header. No profile
    // fills none, as libjxl accepts.
    public void SetFromIcc(ReadOnlySpan<byte> icc)
    {
        int position = 0;
        for (int i = 0; i < AppData.Length; i++)
        {
            if (AppMarkerTypes[i] != JxlAppMarkerType.Icc)
            {
                continue;
            }

            int length = AppData[i].Length - 17;
            if (position + length > icc.Length)
            {
                throw Malformed(
                    $"The JPEG XL jbrd box's ICC segments hold more than the {icc.Length}-byte profile of the codestream."
                );
            }

            icc.Slice(position, length).CopyTo(AppData[i].AsSpan(17));
            position += length;
        }

        if (position != icc.Length && position != 0)
        {
            throw Malformed($"The JPEG XL jbrd box's ICC segments hold {position} of the profile's {icc.Length} bytes.");
        }
    }

    internal static MalformedFileException Malformed(string message) => new(message);

    private static int DivCeil(int value, int divisor) => (int)(((long)value + divisor - 1) / divisor);

    private static uint SegmentSize(uint size) =>
        size >= 3 ? size : throw Malformed($"The JPEG XL jbrd box declares a {size}-byte segment.");

    private static long BlockIndexDelta(JxlFields fields) =>
        fields.U32(Zero, JxlU32.BitsOffset(3, 1), JxlU32.BitsOffset(5, 9), JxlU32.BitsOffset(28, 41), 0);

    // CheckHasEnoughBits.
    private static void CheckEnoughBits(JxlBitReader reader, long bits)
    {
        if (reader.Position + bits > reader.Length)
        {
            throw Malformed($"The JPEG XL jbrd box ends before the {bits} bits it declares at bit {reader.Position}.");
        }
    }

    private static JxlJpegHuffmanCode ReadHuffmanCode(JxlFields fields)
    {
        var code = new JxlJpegHuffmanCode();
        bool isAc = fields.Bool(false);
        uint id = fields.Bits(2, 0);
        code.SlotId = (int)(((isAc ? 1u : 0u) << 4) | id);
        code.IsLast = fields.Bool(true);
        long symbols = 0;
        for (int i = 0; i <= HuffmanMaxBitLength; i++)
        {
            code.Counts[i] = fields.U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.BitsOffset(3, 2), JxlU32.BitsOffset(8, 0), 0);
            symbols += code.Counts[i];
        }

        if (symbols < 1)
        {
            throw Malformed("A JPEG XL jbrd Huffman table is empty.");
        }

        if (symbols > code.Values.Length)
        {
            throw Malformed($"A JPEG XL jbrd Huffman table has {symbols} symbols.");
        }

        // Presence flags for the 4 x 64 symbols and the sentinel.
        Span<ulong> slots = stackalloc ulong[5];
        for (int i = 0; i < symbols; i++)
        {
            uint value = fields.U32(
                JxlU32.BitsOffset(2, 0),
                JxlU32.BitsOffset(2, 4),
                JxlU32.BitsOffset(4, 8),
                JxlU32.BitsOffset(8, 1),
                0
            );
            code.Values[i] = value;
            slots[(int)(value >> 6)] |= 1UL << (int)(value & 0x3F);
        }

        if (code.Values[symbols - 1] != HuffmanAlphabetSize)
        {
            throw Malformed("A JPEG XL jbrd Huffman table does not end with its sentinel symbol.");
        }

        if (slots[4] != 1)
        {
            throw Malformed("A JPEG XL jbrd Huffman table repeats its sentinel symbol.");
        }

        long distinct = 1;
        for (int i = 0; i < 4; i++)
        {
            distinct += BitOperations.PopCount(slots[i]);
        }

        if (distinct != symbols)
        {
            throw Malformed("A JPEG XL jbrd Huffman table repeats a symbol.");
        }

        if (!isAc && ((slots[0] >> DcAlphabetSize) | slots[1] | slots[2] | slots[3]) != 0)
        {
            throw Malformed("A JPEG XL jbrd DC Huffman table has a symbol past the DC range.");
        }

        return code;
    }

    // Each scan's tables are defined by a DHT before it, the DC table unless a progressive scan holds no DC, the AC
    // table unless it holds only DC.
    private void CheckTablesDefinedBeforeUse()
    {
        int dht = 0;
        int scanIndex = 0;
        bool progressive = false;
        Span<bool> acDefined = stackalloc bool[MaxHuffmanTables];
        Span<bool> dcDefined = stackalloc bool[MaxHuffmanTables];
        foreach (byte marker in MarkerOrder)
        {
            if (marker == 0xC2)
            {
                progressive = true;
            }
            else if (marker == 0xC4)
            {
                while (dht < HuffmanCodes.Length)
                {
                    var code = HuffmanCodes[dht++];
                    int index = code.SlotId;
                    if ((index & 0x10) != 0)
                    {
                        acDefined[index - 0x10] = true;
                    }
                    else
                    {
                        dcDefined[index] = true;
                    }

                    if (code.IsLast)
                    {
                        break;
                    }
                }
            }
            else if (marker == 0xDA)
            {
                var scan = Scans[scanIndex++];
                foreach (var component in scan.Components)
                {
                    bool wantDc = !progressive || scan.Ss == 0;
                    if (wantDc && !dcDefined[(int)component.DcTable])
                    {
                        throw Malformed("A JPEG XL jbrd scan uses a DC Huffman table before it is defined.");
                    }

                    bool wantAc = !progressive || scan.Ss != 0 || scan.Se != 0;
                    if (wantAc && !acDefined[(int)component.AcTable])
                    {
                        throw Malformed("A JPEG XL jbrd scan uses an AC Huffman table before it is defined.");
                    }
                }
            }
        }
    }
}
