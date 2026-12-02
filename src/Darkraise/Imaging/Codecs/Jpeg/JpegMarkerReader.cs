// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdmarker.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Globalization;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>
/// Walks a JPEG's segments up to its first SOS header as libjpeg's <c>read_markers</c> does. Every refusal names the marker
/// and the offset of its <c>FF</c>. The checks libjpeg makes when a scan starts (<c>jdinput.c</c>, the entropy decoders'
/// <c>start_pass</c>) run in <see cref="StartScan"/>, which a decode applies to every scan and an identify to none.
/// </summary>
internal static class JpegMarkerReader
{
    private const int Sof0 = 0xC0;
    private const int Dht = 0xC4;
    private const int Jpg = 0xC8;
    private const int Dac = 0xCC;
    private const int Rst0 = 0xD0;
    private const int Rst7 = 0xD7;
    private const int Soi = 0xD8;
    private const int Eoi = 0xD9;
    private const int Sos = 0xDA;
    private const int Dqt = 0xDB;
    private const int Dnl = 0xDC;
    private const int Dri = 0xDD;
    private const int App0 = 0xE0;
    private const int App1 = 0xE1;
    private const int App2 = 0xE2;
    private const int App13 = 0xED;
    private const int App14 = 0xEE;
    private const int App15 = 0xEF;
    private const int Com = 0xFE;
    private const int Tem = 0x01;

    private const int MaxSamplingFactor = 4;
    private const int MaxCompsInScan = 4;
    private const int MaxBlocksInMcu = 10;
    private const int SkipCheckInterval = 4096;

    private const int MaxDimension = 65500;

    // jpeg_natural_order: the natural-order index of each zigzag position.
    private static ReadOnlySpan<byte> NaturalOrder =>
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
        ];

    /// <summary>Reads every segment up to and including the first SOS header.</summary>
    /// <param name="input">The file.</param>
    /// <param name="limits">The image size limits, checked at the frame header before anything is sized from it.</param>
    /// <param name="stopAtFirstSos">
    /// True for an identify, which stops after the SOS header as <c>jpeg_read_header</c> does; false for a decode, which
    /// also runs <see cref="StartScan"/> on the first scan.
    /// </param>
    /// <param name="ct">Checked once per segment.</param>
    public static JpegHeaders ReadHeaders(JpegInput input, DecodeLimits limits, bool stopAtFirstSos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(limits);
        var headers = new JpegHeaders();
        var metadata = new JpegMetadataCollector(limits);
        FirstMarker(input);
        ct.ThrowIfCancellationRequested();
        while (true)
        {
            int marker = NextMarker(input, headers, ct, out long offset);
            ct.ThrowIfCancellationRequested();
            switch (marker)
            {
                case 0xC0 or 0xC1 or 0xC2 or 0xC3 or 0xC9 or 0xCA or 0xCB:
                    if (headers.Frame is not null)
                        throw Malformed(marker, offset, "the file has a second frame header");
                    headers.Frame = ReadSof(input, marker, offset, limits);
                    break;
                case 0xC5 or 0xC6 or 0xC7 or Jpg or 0xCD or 0xCE or 0xCF:
                    throw Unsupported(marker, offset, "hierarchical and extension frames are not supported");
                case Sos:
                    if (headers.Frame is null)
                        throw Malformed(marker, offset, "the scan comes before any frame header");
                    headers.FirstSosOffset = offset;
                    headers.FirstScan = ReadSos(input, headers.Frame, offset);
                    headers.Jfif = metadata.Jfif;
                    headers.Adobe = metadata.Adobe;
                    headers.Metadata = metadata.Build();
                    if (!stopAtFirstSos)
                        StartScan(headers, headers.FirstScan, offset, firstScan: true);
                    return headers;
                case Eoi:
                    throw Malformed(marker, offset, "the file ends before its first scan");
                case Soi:
                    throw Malformed(marker, offset, "the file has a second SOI");
                case Dac:
                    ReadDac(input, headers.ArithmeticConditioning, offset);
                    break;
                case Dht:
                    ReadDht(input, headers, offset);
                    break;
                case Dqt:
                    ReadDqt(input, headers.QuantTables, offset);
                    break;
                case Dri:
                    headers.RestartInterval = ReadDri(input, offset);
                    break;
                case App0 or App14:
                    ExamineApp(input, marker, offset, metadata);
                    break;
                case App1 or App2 or App13:
                    CollectApp(input, marker, offset, metadata);
                    break;
                case >= App0 and <= App15 or Com or Dnl:
                    SkipVariable(input, marker, offset);
                    break;
                case >= Rst0 and <= Rst7 or Tem:
                    break;
                default:
                    throw Malformed(marker, offset, "unknown marker");
            }
        }
    }

    /// <summary>
    /// The checks libjpeg makes as a scan starts: the MCU size (<c>per_scan_setup</c>), the quantization tables
    /// (<c>latch_quant_tables</c>), the scan parameters for the frame type and the entropy tables the scan uses. The first
    /// scan of a sequential Huffman frame first gets the standard tables in slots 0 and 1 (<c>jinit_huff_decoder</c>).
    /// </summary>
    public static void StartScan(JpegHeaders headers, JpegScan scan, long offset, bool firstScan)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(scan);
        JpegFrame frame = headers.Frame;

        if (scan.Components.Length > 1 && scan.Components.Sum(c => c.H * c.V) > MaxBlocksInMcu)
            throw Malformed(Sos, offset, $"an MCU holds more than {MaxBlocksInMcu} blocks");

        if (!frame.Lossless)
            foreach (var component in scan.Components)
                if (component.QuantTable >= 4 || headers.QuantTables[component.QuantTable] is null)
                    throw Malformed(Sos, offset, $"quantization table {component.QuantTable} is not defined");

        bool dcBand = scan.Ss == 0;
        if (frame.Lossless)
        {
            if (scan.Ss is < 1 or > 7 || scan.Se != 0 || scan.Ah != 0 || scan.Al >= frame.Precision)
                throw BadProgression(scan, offset);
        }
        else if (frame.Progressive)
        {
            bool bad = dcBand ? scan.Se != 0 : scan.Ss > scan.Se || scan.Se > 63 || scan.Components.Length != 1;
            if ((scan.Ah != 0 && scan.Al != scan.Ah - 1) || scan.Al > 13)
                bad = true;
            if (bad)
                throw BadProgression(scan, offset);
        }

        // Arithmetic selectors are 4-bit and libjpeg has 16 conditioning tables, so every selector names one.
        if (frame.Arithmetic)
            return;

        if (firstScan && !frame.Progressive && !frame.Lossless)
            JpegStandardHuffmanTables.InstallMissing(headers);
        for (int i = 0; i < scan.Components.Length; i++)
        {
            bool needsDc = frame.Lossless || !frame.Progressive || (dcBand && scan.Ah == 0);
            bool needsAc = !frame.Lossless && (!frame.Progressive || !dcBand);
            if (needsDc)
                RequireHuffman(headers.HuffmanDc, scan.DcTable[i], "DC", offset);
            if (needsAc)
                RequireHuffman(headers.HuffmanAc, scan.AcTable[i], "AC", offset);
        }
    }

    /// <summary>
    /// Reads the segments after a scan's entropy data, as libjpeg's <c>read_markers</c> does between scans: tables and
    /// the restart interval update <paramref name="headers"/>, application and comment segments are skipped, and the
    /// next SOS header is read, checked with <see cref="StartScan"/> and returned. Returns null at EOI or when the file
    /// ends first.
    /// </summary>
    /// <param name="input">The file, positioned just past the previous scan's entropy data.</param>
    /// <param name="headers">The headers the first scan was read with.</param>
    /// <param name="warnings">
    /// Gets the corrupt-data warning for bytes discarded before a marker, and the truncation warning once a read runs past
    /// the end of a file read in <see cref="JpegInput.PadWithEoi"/> mode.
    /// </param>
    /// <param name="ct">Checked once per segment.</param>
    /// <param name="offset">The offset of the SOS or EOI marker's <c>FF</c>, or -1 when the file ends before either.</param>
    public static JpegScan? ReadNextScan(
        JpegInput input,
        JpegHeaders headers,
        JpegWarnings warnings,
        CancellationToken ct,
        out long offset
    )
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(warnings);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            int marker = FindMarker(input, headers, warnings, out offset, ct);
            switch (marker)
            {
                case < 0:
                    offset = -1;
                    return null;
                case Sos:
                    JpegScan scan = ReadSos(input, headers.Frame, offset);
                    StartScan(headers, scan, offset, firstScan: false);
                    return scan;
                case Eoi:
                    return null;
                case 0xC0 or 0xC1 or 0xC2 or 0xC3 or 0xC9 or 0xCA or 0xCB:
                    throw Malformed(marker, offset, "the file has a second frame header");
                case 0xC5 or 0xC6 or 0xC7 or Jpg or 0xCD or 0xCE or 0xCF:
                    throw Unsupported(marker, offset, "hierarchical and extension frames are not supported");
                case Soi:
                    throw Malformed(marker, offset, "the file has a second SOI");
                case Dac:
                    ReadDac(input, headers.ArithmeticConditioning, offset);
                    break;
                case Dht:
                    ReadDht(input, headers, offset);
                    break;
                case Dqt:
                    ReadDqt(input, headers.QuantTables, offset);
                    break;
                case Dri:
                    headers.RestartInterval = ReadDri(input, offset);
                    break;
                case >= App0 and <= App15 or Com or Dnl:
                    SkipVariable(input, marker, offset);
                    break;
                case >= Rst0 and <= Rst7 or Tem:
                    break;
                default:
                    throw Malformed(marker, offset, "unknown marker");
            }
        }
    }

    /// <summary>The marker's name as libjpeg's messages and the codec's errors spell it.</summary>
    public static string MarkerName(int marker) =>
        marker switch
        {
            Dht => "DHT",
            Jpg => "JPG",
            Dac => "DAC",
            >= Sof0 and <= 0xCF => "SOF" + (marker - Sof0).ToString(CultureInfo.InvariantCulture),
            >= Rst0 and <= Rst7 => "RST" + (marker - Rst0).ToString(CultureInfo.InvariantCulture),
            Soi => "SOI",
            Eoi => "EOI",
            Sos => "SOS",
            Dqt => "DQT",
            Dnl => "DNL",
            Dri => "DRI",
            >= App0 and <= App15 => "APP" + (marker - App0).ToString(CultureInfo.InvariantCulture),
            Com => "COM",
            Tem => "TEM",
            _ => "marker 0x" + marker.ToString("X2", CultureInfo.InvariantCulture),
        };

    // first_marker: the file must start with FF D8, with no fill or garbage before it.
    private static void FirstMarker(JpegInput input)
    {
        ReadOnlySpan<byte> start = input.Read(2);
        if (start.Length < 2 || start[0] != 0xFF || start[1] != Soi)
            throw Malformed(Soi, 0, "the file does not start with an SOI marker");
    }

    // next_marker: skips non-FF bytes (counted as discarded), fill FFs and stuffed FF 00 pairs (counted too).
    private static int NextMarker(JpegInput input, JpegHeaders headers, CancellationToken ct, out long offset)
    {
        int marker = TryNextMarker(input, headers, ct, out offset);
        return marker >= 0 ? marker : throw EndBeforeScan(input);
    }

    // next_marker, returning -1 when the file ends first. A file source reads the skipped bytes one at a time, so the
    // token is checked every SkipCheckInterval bytes read, fill FFs and stuffed FF 00 pairs included: a long run of
    // garbage stays cancellable.
    private static int TryNextMarker(JpegInput input, JpegHeaders headers, CancellationToken ct, out long offset)
    {
        offset = -1;
        long scanned = 0;
        while (true)
        {
            input.Prefetch(2);
            int c = input.ReadByte();
            while (c != 0xFF)
            {
                if (c < 0)
                    return -1;
                headers.DiscardedBytes++;
                if (++scanned % SkipCheckInterval == 0)
                    ct.ThrowIfCancellationRequested();
                c = input.ReadByte();
            }
            do
            {
                c = input.ReadByte();
                if (++scanned % SkipCheckInterval == 0)
                    ct.ThrowIfCancellationRequested();
                if (c < 0)
                    return -1;
            } while (c == 0xFF);
            if (c != 0)
            {
                offset = input.Position - 2;
                return c;
            }
            headers.DiscardedBytes += 2;
        }
    }

    /// <summary>
    /// <c>next_marker</c> after entropy data: the next marker, with the warnings <see cref="ReadNextScan"/> describes, or -1
    /// when the file ends first outside <see cref="JpegInput.PadWithEoi"/> mode.
    /// </summary>
    public static int FindMarker(
        JpegInput input,
        JpegHeaders headers,
        JpegWarnings warnings,
        out long offset,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(warnings);
        int marker = TryNextMarker(input, headers, ct, out offset);
        if (input.ReadPastEnd)
            warnings.InputEnded();
        if (headers.DiscardedBytes > 0)
        {
            warnings.Corrupt(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Corrupt JPEG data: {headers.DiscardedBytes} extraneous bytes before marker 0x{marker:x2}."
                )
            );
            headers.DiscardedBytes = 0;
        }
        return marker;
    }

    private static MalformedFileException EndBeforeScan(JpegInput input) =>
        Malformed(Sos, input.Position, "the file ends before its first scan");

    // The two-byte length and the parameters it covers; a length below 2 leaves an empty segment, as libjpeg's checks see it.
    private static ReadOnlySpan<byte> ReadSegment(JpegInput input, int marker, long offset)
    {
        ReadOnlySpan<byte> lengthBytes = input.Read(2);
        if (lengthBytes.Length < 2)
            throw Malformed(marker, offset, "the segment runs past the end of the file");
        int length = (lengthBytes[0] << 8) | lengthBytes[1];
        if (length < 2)
            throw Malformed(marker, offset, $"the segment length {length} is below 2");
        ReadOnlySpan<byte> body = input.Read(length - 2);
        if (body.Length < length - 2)
            throw Malformed(marker, offset, "the segment runs past the end of the file");
        return body;
    }

    // skip_variable: a length below 2 skips nothing; a skip past the end surfaces at the next marker read, which in
    // PadWithEoi mode reads on through the FF D9 pairs as skip_input_data does.
    private static void SkipVariable(JpegInput input, int marker, long offset)
    {
        ReadOnlySpan<byte> lengthBytes = input.Read(2);
        if (lengthBytes.Length < 2)
            throw Malformed(marker, offset, "the segment runs past the end of the file");
        int length = (lengthBytes[0] << 8) | lengthBytes[1];
        if (length > 2)
            input.Position = input.PadWithEoi ? input.Position + length - 2 : Math.Min(input.Position + length - 2, input.Length);
    }

    // get_interesting_appn: the first 14 bytes at most go to examine_app0 or examine_app14, the rest is skipped.
    private static void ExamineApp(JpegInput input, int marker, long offset, JpegMetadataCollector metadata)
    {
        int length = ReadAppLength(input, marker, offset);
        long end = input.Position + length;
        ReadOnlySpan<byte> data = ReadAppBytes(input, marker, offset, Math.Min(length, 14));
        if (marker == App0)
            metadata.ExamineApp0(data);
        else
            metadata.ExamineApp14(data);
        input.Position = Math.Min(end, input.Length);
    }

    // An APP1, APP2 or APP13 body the collector may keep: it sees the signature first and charges the kept bytes before
    // the whole body is read.
    private static void CollectApp(JpegInput input, int marker, long offset, JpegMetadataCollector metadata)
    {
        int length = ReadAppLength(input, marker, offset);
        long start = input.Position;
        ReadOnlySpan<byte> prefix = ReadAppBytes(input, marker, offset, Math.Min(length, JpegMetadataCollector.PrefixLength));
        JpegMetadataBlock block = metadata.Charge(marker, prefix, length);
        if (block != JpegMetadataBlock.None)
        {
            input.Position = start;
            metadata.Keep(block, ReadAppBytes(input, marker, offset, length));
        }
        input.Position = Math.Min(start + length, input.Length);
    }

    // The body length of an APPn; a declared length below 2 leaves an empty body, as libjpeg reads it.
    private static int ReadAppLength(JpegInput input, int marker, long offset)
    {
        ReadOnlySpan<byte> lengthBytes = input.Read(2);
        if (lengthBytes.Length < 2)
            throw Malformed(marker, offset, "the segment runs past the end of the file");
        return Math.Max(0, ((lengthBytes[0] << 8) | lengthBytes[1]) - 2);
    }

    private static ReadOnlySpan<byte> ReadAppBytes(JpegInput input, int marker, long offset, int count)
    {
        ReadOnlySpan<byte> bytes = input.Read(count);
        if (bytes.Length < count)
            throw Malformed(marker, offset, "the segment runs past the end of the file");
        return bytes;
    }

    // get_sof plus the frame checks of jdinput.c's initial_setup, made here so the refusal names the frame header.
    private static JpegFrame ReadSof(JpegInput input, int marker, long offset, DecodeLimits limits)
    {
        ReadOnlySpan<byte> p = ReadSegment(input, marker, offset);
        if (p.Length < 6)
            throw Malformed(marker, offset, "the frame header is too short");
        int precision = p[0];
        int height = (p[1] << 8) | p[2];
        int width = (p[3] << 8) | p[4];
        int count = p[5];
        bool lossless = marker is 0xC3 or 0xCB;

        if (height == 0 && width > 0 && count > 0)
            throw Unsupported(marker, offset, "a height of 0 defined later by a DNL marker is not supported");
        if (width == 0 || height == 0 || count == 0)
            throw Malformed(marker, offset, $"the frame is empty ({width}x{height}, {count} components)");
        if (p.Length != 6 + (count * 3))
            throw Malformed(marker, offset, $"the length does not fit {count} components");
        limits.CheckImage(width, height);
        if (width > MaxDimension || height > MaxDimension)
            throw Unsupported(marker, offset, $"a side over {MaxDimension} pixels is not supported");
        if (lossless ? precision is < 2 or > 16 : precision is not (8 or 12))
            throw Malformed(marker, offset, $"a precision of {precision} bits is not valid for this frame type");
        if (count is 2 or > 4)
            throw Unsupported(marker, offset, $"{count} components are not supported");

        var raw = new (int Id, int H, int V, int Q)[count];
        int maxH = 1,
            maxV = 1;
        for (int i = 0; i < count; i++)
        {
            int at = 6 + (i * 3);
            int h = p[at + 1] >> 4,
                v = p[at + 1] & 15;
            if (h is < 1 or > MaxSamplingFactor || v is < 1 or > MaxSamplingFactor)
                throw Malformed(marker, offset, $"component {p[at]} has sampling factors {h}x{v}");
            raw[i] = (p[at], h, v, p[at + 2]);
            maxH = Math.Max(maxH, h);
            maxV = Math.Max(maxV, v);
        }

        int unit = lossless ? 1 : 8;
        var components = new JpegComponent[count];
        for (int i = 0; i < count; i++)
            components[i] = new JpegComponent
            {
                Id = raw[i].Id,
                Index = i,
                H = raw[i].H,
                V = raw[i].V,
                QuantTable = raw[i].Q,
                BlocksPerLine = DivRoundUp((long)width * raw[i].H, maxH * unit),
                BlockRows = DivRoundUp((long)height * raw[i].V, maxV * unit),
            };
        return new JpegFrame
        {
            Marker = marker,
            Offset = offset,
            Precision = precision,
            Width = width,
            Height = height,
            Components = components,
            Progressive = marker is 0xC2 or 0xCA,
            Arithmetic = marker >= 0xC9,
            Lossless = lossless,
            MaxH = maxH,
            MaxV = maxV,
            McusPerLine = DivRoundUp(width, maxH * unit),
            McuRows = DivRoundUp(height, maxV * unit),
        };
    }

    private static JpegScan ReadSos(JpegInput input, JpegFrame frame, long offset)
    {
        ReadOnlySpan<byte> p = ReadSegment(input, Sos, offset);
        int n = p.Length > 0 ? p[0] : 0;
        if (p.Length != 4 + (n * 2) || n is < 1 or > MaxCompsInScan)
            throw Malformed(Sos, offset, $"the length does not fit a scan of {n} components");
        var components = new JpegComponent[n];
        int[] dc = new int[n],
            ac = new int[n];
        for (int i = 0; i < n; i++)
        {
            int id = p[1 + (i * 2)],
                tables = p[2 + (i * 2)];
            JpegComponent? found = null;
            foreach (var candidate in frame.Components)
                if (candidate.Id == id && Array.IndexOf(components, candidate, 0, i) < 0)
                {
                    found = candidate;
                    break;
                }
            components[i] = found ?? throw Malformed(Sos, offset, $"component {id} is not in the frame or repeats");
            dc[i] = tables >> 4;
            ac[i] = tables & 15;
        }
        int rest = 1 + (n * 2);
        return new JpegScan
        {
            Components = components,
            Ss = p[rest],
            Se = p[rest + 1],
            Ah = p[rest + 2] >> 4,
            Al = p[rest + 2] & 15,
            DcTable = dc,
            AcTable = ac,
            DataOffset = input.Position,
        };
    }

    private static void ReadDac(JpegInput input, JpegArithmeticConditioning conditioning, long offset)
    {
        ReadOnlySpan<byte> p = ReadSegment(input, Dac, offset);
        if (p.Length % 2 != 0)
            throw Malformed(Dac, offset, "the length does not fit whole entries");
        for (int i = 0; i < p.Length; i += 2)
        {
            int index = p[i],
                value = p[i + 1];
            if (index >= 2 * JpegArithmeticConditioning.Tables)
                throw Malformed(Dac, offset, $"table index {index} does not exist");
            if (index >= JpegArithmeticConditioning.Tables)
            {
                conditioning.AcK[index - JpegArithmeticConditioning.Tables] = (byte)value;
                continue;
            }
            if ((value & 15) > value >> 4)
                throw Malformed(Dac, offset, $"the DC conditioning value 0x{value:X2} has L above U");
            conditioning.DcL[index] = (byte)(value & 15);
            conditioning.DcU[index] = (byte)(value >> 4);
        }
    }

    private static void ReadDht(JpegInput input, JpegHeaders headers, long offset)
    {
        ReadOnlySpan<byte> p = ReadSegment(input, Dht, offset);
        int at = 0;
        while (p.Length - at > 16)
        {
            int index = p[at];
            byte[] bits = new byte[17];
            int count = 0;
            for (int i = 1; i <= 16; i++)
            {
                bits[i] = p[at + i];
                count += bits[i];
            }
            at += 17;
            if (count > 256 || count > p.Length - at)
                throw Malformed(Dht, offset, $"a table of {count} values does not fit");
            byte[] values = AllocationHook.Allocate<byte>(count);
            p.Slice(at, count).CopyTo(values);
            at += count;
            bool isAc = (index & 0x10) != 0;
            int slot = isAc ? index - 0x10 : index;
            if (slot >= 4)
                throw Malformed(Dht, offset, $"table index 0x{index:X2} does not exist");
            (isAc ? headers.HuffmanAc : headers.HuffmanDc)[slot] = new JpegHuffmanTable(bits, values);
        }
        if (at != p.Length)
            throw Malformed(Dht, offset, "the length does not fit whole tables");
    }

    private static void ReadDqt(JpegInput input, ushort[]?[] tables, long offset)
    {
        ReadOnlySpan<byte> p = ReadSegment(input, Dqt, offset);
        int at = 0;
        while (at < p.Length)
        {
            int wide = p[at] >> 4,
                index = p[at] & 15;
            at++;
            if (index >= 4)
                throw Malformed(Dqt, offset, $"table index {index} does not exist");
            int size = wide != 0 ? 128 : 64;
            if (p.Length - at < size)
                throw Malformed(Dqt, offset, "the length does not fit whole tables");
            var table = new ushort[64];
            for (int i = 0; i < 64; i++)
                table[NaturalOrder[i]] = wide != 0 ? (ushort)((p[at + (2 * i)] << 8) | p[at + (2 * i) + 1]) : p[at + i];
            tables[index] = table;
            at += size;
        }
    }

    private static int ReadDri(JpegInput input, long offset)
    {
        ReadOnlySpan<byte> p = ReadSegment(input, Dri, offset);
        if (p.Length != 2)
            throw Malformed(Dri, offset, $"the length is {p.Length + 2}, not 4");
        return (p[0] << 8) | p[1];
    }

    private static void RequireHuffman(JpegHuffmanTable?[] tables, int index, string kind, long offset)
    {
        if (index >= 4 || tables[index] is null)
            throw Malformed(Sos, offset, $"{kind} Huffman table {index} is not defined");
    }

    private static MalformedFileException BadProgression(JpegScan scan, long offset) =>
        Malformed(
            Sos,
            offset,
            $"the scan parameters Ss={scan.Ss}, Se={scan.Se}, Ah={scan.Ah}, Al={scan.Al} are not valid for the frame"
        );

    private static int DivRoundUp(long value, int divisor) => (int)((value + divisor - 1) / divisor);

    private static MalformedFileException Malformed(int marker, long offset, string reason) =>
        new($"{MarkerName(marker)} at offset {offset.ToString(CultureInfo.InvariantCulture)}: {reason}");

    private static UnsupportedFormatException Unsupported(int marker, long offset, string reason) =>
        new($"{MarkerName(marker)} at offset {offset.ToString(CultureInfo.InvariantCulture)}: {reason}");
}
