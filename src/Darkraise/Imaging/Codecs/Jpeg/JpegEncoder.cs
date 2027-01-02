// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jcparam.c, src/jcmaster.c, src/jcprepct.c, src/jcsample.c, src/jccoefct.c and src/jcdctmgr.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using Darkraise.Imaging.Codecs.Dct;
using Darkraise.Imaging.Pixels;
using Darkraise.IO.Bits;

namespace Darkraise.Imaging.Codecs.Jpeg;

// One component of the frame, with jcmaster.c initial_setup's geometry: blocks covering the downsampled plane, and
// BlocksAcross rounded up to whole MCUs, the dummy blocks jccoefct.c adds at the right edge.
internal sealed class JpegEncodeComponent
{
    public JpegEncodeComponent(int id, int h, int v, int table, int maxH, int maxV, int width, int height)
    {
        Id = id;
        H = h;
        V = v;
        QuantTable = table;
        DcTable = table;
        AcTable = table;
        WidthInBlocks = DivRoundUp(width * h, maxH * 8);
        HeightInBlocks = DivRoundUp(height * v, maxV * 8);
        BlocksAcross = DivRoundUp(WidthInBlocks, h) * h;
        SampleWidth = WidthInBlocks * 8;
    }

    public int Id { get; }
    public int H { get; }
    public int V { get; }
    public int QuantTable { get; }
    public int DcTable { get; }
    public int AcTable { get; }
    public int WidthInBlocks { get; }
    public int HeightInBlocks { get; }
    public int BlocksAcross { get; }
    public int SampleWidth { get; }

    private static int DivRoundUp(long a, int b) => (int)((a + b - 1) / b);
}

// The compressor libjpeg-turbo runs after jpeg_set_defaults and jpeg_set_quality(quality, TRUE): JFIF APP0, quant
// tables 0 (luminance) and 1 (chrominance) scaled by jpeg_quality_scaling and limited to 255, the Annex K Huffman
// tables or, with OptimizeHuffman, tables jpeg_gen_optimal_table builds from a statistics pass, and one interleaved
// sequential scan (a lone gray component is its own scan); with Progressive, SOF2 and jpeg_simple_progression's
// scans. Colour runs as YCbCr with luma sampled 2x2 (4:2:0), 2x1 (4:2:2) or 1x1 (4:4:4) and chroma 1x1; gray as one
// component. The caller's EXIF (stamped with the frame's orientation), XMP, ICC and IPTC follow the APP0, in that
// order. The prep controller's edge expansion (the last column and row repeated out to whole blocks and iMCU rows)
// and the coefficient controller's dummy blocks (zero AC, DC copied from the last real block of the MCU) decide the
// bytes at sizes that are not multiples of the MCU.
internal static class JpegEncoder
{
    private const int MaxDimension = 65500;

    // Tests see each iMCU row the encoder reaches, after its token check.
    [ThreadStatic]
    internal static Action<int>? RowHook;

    private static ReadOnlySpan<ushort> LuminanceQuant =>
        [
            16,
            11,
            10,
            16,
            24,
            40,
            51,
            61,
            12,
            12,
            14,
            19,
            26,
            58,
            60,
            55,
            14,
            13,
            16,
            24,
            40,
            57,
            69,
            56,
            14,
            17,
            22,
            29,
            51,
            87,
            80,
            62,
            18,
            22,
            37,
            56,
            68,
            109,
            103,
            77,
            24,
            35,
            55,
            64,
            81,
            104,
            113,
            92,
            49,
            64,
            78,
            87,
            103,
            121,
            120,
            101,
            72,
            92,
            95,
            98,
            112,
            100,
            103,
            99,
        ];

    private static ReadOnlySpan<ushort> ChrominanceQuant =>
        [
            17,
            18,
            24,
            47,
            99,
            99,
            99,
            99,
            18,
            21,
            26,
            66,
            99,
            99,
            99,
            99,
            24,
            26,
            56,
            99,
            99,
            99,
            99,
            99,
            47,
            66,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
            99,
        ];

    public static void Encode(
        EncodeFrame frame,
        ImageMetadata? metadata,
        JpegEncoderOptions options,
        Stream output,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        output.Write(Build(frame, metadata, options, cancellationToken).WrittenSpan);
    }

    /// <summary>The whole file, built in memory; nothing is written anywhere.</summary>
    public static ArrayBufferWriter<byte> Build(
        EncodeFrame frame,
        ImageMetadata? metadata,
        JpegEncoderOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(options);
        PixelBuffer buffer = frame.Buffer;
        if (buffer.Width > MaxDimension || buffer.Height > MaxDimension)
            throw new ArgumentException(
                $"JPEG holds at most {MaxDimension} pixels per side, not {buffer.Width}x{buffer.Height}.",
                nameof(frame)
            );
        byte[]? exif = ExifOrientation.Stamp(metadata?.Exif, buffer.Orientation);
        CheckLimits(exif, metadata);

        var source = new SampleSource(buffer, options.Subsampling);
        JpegEncodeComponent[] components = source.Components;

        int scale = QualityScaling(options.Quality);
        ushort[][] quant = source.Gray
            ? [ScaleTable(LuminanceQuant, scale)]
            : [ScaleTable(LuminanceQuant, scale), ScaleTable(ChrominanceQuant, scale)];
        JpegQuantizer[] quantizers = Array.ConvertAll(quant, table => new JpegQuantizer(table));

        var written = new ArrayBufferWriter<byte>();
        var markers = new JpegMarkerWriter(written);
        markers.WriteSoi();
        markers.WriteJfifApp0();
        if (exif is { Length: > 0 })
            markers.WriteExif(exif);
        if (metadata?.Xmp is { Length: > 0 } xmp)
            markers.WriteXmp(xmp);
        if (metadata?.IccProfile is { Length: > 0 } icc)
            markers.WriteIccProfile(icc);
        if (metadata?.Iptc is { Length: > 0 } iptc)
            markers.WriteIptc(iptc);

        int imcuRows = source.ImcuRows;
        bool wholeImage = options.OptimizeHuffman || options.Progressive;
        var coefficients = new CoefficientRows(components, wholeImage ? imcuRows : 1);
        if (wholeImage)
        {
            for (int row = 0; row < imcuRows; row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                RowHook?.Invoke(row);
                source.Fill(row);
                coefficients.Compute(row, imcuRows, source, quantizers);
            }
        }
        if (options.Progressive)
        {
            coefficients.ToZigzag();
            WriteFrameHeader(markers, components, quant, buffer.Width, buffer.Height, JpegMarkerWriter.Sof2);
            EncodeScans(written, markers, components, coefficients, quant.Length, imcuRows, cancellationToken);
            markers.WriteEoi();
            return written;
        }

        JpegHuffmanTable[] dcTables,
            acTables;
        if (options.OptimizeHuffman)
            (dcTables, acTables) = OptimalTables(components, coefficients, quant.Length, imcuRows, cancellationToken);
        else
        {
            dcTables = new JpegHuffmanTable[quant.Length];
            acTables = new JpegHuffmanTable[quant.Length];
            for (int t = 0; t < quant.Length; t++)
            {
                dcTables[t] = JpegStandardHuffmanTables.Standard(ac: false, t);
                acTables[t] = JpegStandardHuffmanTables.Standard(ac: true, t);
            }
        }

        WriteFrameHeader(markers, components, quant, buffer.Width, buffer.Height, JpegMarkerWriter.Sof0);
        WriteScanHeader(markers, components, dcTables, acTables);

        var dc = new HuffmanScanEncoder.DerivedTable[quant.Length];
        var ac = new HuffmanScanEncoder.DerivedTable[quant.Length];
        for (int t = 0; t < quant.Length; t++)
        {
            dc[t] = HuffmanScanEncoder.Derive(dcTables[t], dc: true);
            ac[t] = HuffmanScanEncoder.Derive(acTables[t], dc: false);
        }
        var bits = new MsbBitWriter(written, ByteStuffing.Jpeg);
        var writer = new BlockWriter(bits, components, dc, ac);
        for (int row = 0; row < imcuRows; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RowHook?.Invoke(row);
            if (!options.OptimizeHuffman)
            {
                source.Fill(row);
                coefficients.Compute(row, imcuRows, source, quantizers);
            }
            coefficients.ForEachBlock(row, writer);
        }
        HuffmanScanEncoder.Finish(bits);
        markers.WriteEoi();
        return written;
    }

    // exif is the block after the orientation stamp, which the limit applies to.
    private static void CheckLimits(byte[]? exif, ImageMetadata? metadata)
    {
        (MetadataBlock Block, byte[]? Data)[] blocks =
        [
            (MetadataBlock.Exif, exif),
            (MetadataBlock.Xmp, metadata?.Xmp),
            (MetadataBlock.IccProfile, metadata?.IccProfile),
            (MetadataBlock.Iptc, metadata?.Iptc),
        ];
        foreach ((MetadataBlock block, byte[]? data) in blocks)
        {
            long limit = MetadataBlockLimits.For("jpeg", block) ?? long.MaxValue;
            if (data is not null && data.Length > limit)
                throw new ArgumentException(
                    $"JPEG carries a {block} block of at most {limit} bytes, not {data.Length}.",
                    nameof(metadata)
                );
        }
    }

    // jcparam.c jpeg_quality_scaling: quality 1-49 scales the tables by 5000 / quality percent, 50-100 by 200 - 2q.
    internal static int QualityScaling(int quality) => quality < 50 ? 5000 / quality : 200 - (quality * 2);

    // jcparam.c jpeg_add_quant_table with force_baseline.
    private static ushort[] ScaleTable(ReadOnlySpan<ushort> basic, int scale)
    {
        var table = new ushort[64];
        for (int i = 0; i < 64; i++)
            table[i] = (ushort)Math.Clamp(((basic[i] * (long)scale) + 50) / 100, 1, 255);
        return table;
    }

    private static (JpegHuffmanTable[] Dc, JpegHuffmanTable[] Ac) OptimalTables(
        JpegEncodeComponent[] components,
        CoefficientRows coefficients,
        int tables,
        int imcuRows,
        CancellationToken cancellationToken
    )
    {
        long[][] dcCounts = new long[tables][];
        long[][] acCounts = new long[tables][];
        for (int t = 0; t < tables; t++)
        {
            dcCounts[t] = new long[257];
            acCounts[t] = new long[257];
        }
        var counter = new BlockCounter(components, dcCounts, acCounts);
        for (int row = 0; row < imcuRows; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            coefficients.ForEachBlock(row, counter);
        }
        var dc = new JpegHuffmanTable[tables];
        var ac = new JpegHuffmanTable[tables];
        for (int t = 0; t < tables; t++)
        {
            dc[t] = Optimal(dcCounts[t]);
            ac[t] = Optimal(acCounts[t]);
        }
        return (dc, ac);
    }

    private static JpegHuffmanTable Optimal(long[] counts)
    {
        byte[] bits = new byte[17];
        byte[] values = new byte[256];
        JpegGenOptimalTable.Build(counts, bits, values);
        return new JpegHuffmanTable(bits, values);
    }

    // jcmarker.c write_frame_header: one DQT per table in component order, then SOF0 (8-bit Huffman, tables 0 and 1,
    // every quantizer at most 255) or SOF2.
    private static void WriteFrameHeader(
        JpegMarkerWriter markers,
        JpegEncodeComponent[] components,
        ushort[][] quant,
        int width,
        int height,
        byte sof
    )
    {
        bool[] sent = new bool[quant.Length];
        foreach (var component in components)
        {
            if (!sent[component.QuantTable])
            {
                markers.WriteDqt(component.QuantTable, quant[component.QuantTable]);
                sent[component.QuantTable] = true;
            }
        }
        markers.WriteSof(sof, width, height, components);
    }

    // jcparam.c jpeg_simple_progression: the custom script for three YCbCr components, the all-purpose one otherwise.
    private static ProgressiveScanInfo[] SimpleProgression(int components) =>
        components == 3
            ?
            [
                new([0, 1, 2], 0, 0, 0, 1),
                new([0], 1, 5, 0, 2),
                new([2], 1, 63, 0, 1),
                new([1], 1, 63, 0, 1),
                new([0], 6, 63, 0, 2),
                new([0], 1, 63, 2, 1),
                new([0, 1, 2], 0, 0, 1, 0),
                new([2], 1, 63, 1, 0),
                new([1], 1, 63, 1, 0),
                new([0], 1, 63, 1, 0),
            ]
            :
            [
                new([0], 0, 0, 0, 1),
                new([0], 1, 5, 0, 2),
                new([0], 6, 63, 0, 2),
                new([0], 1, 63, 2, 1),
                new([0], 0, 0, 1, 0),
                new([0], 1, 63, 1, 0),
            ];

    // jcmaster.c's passes for a progressive Huffman file: each scan gathers statistics and gets its own optimal tables,
    // except a DC refinement scan, which uses none, then jcmarker.c write_scan_header emits each table the scan uses
    // once, in component order, before the SOS.
    private static void EncodeScans(
        ArrayBufferWriter<byte> written,
        JpegMarkerWriter markers,
        JpegEncodeComponent[] components,
        CoefficientRows coefficients,
        int tableCount,
        int imcuRows,
        CancellationToken cancellationToken
    )
    {
        foreach (ProgressiveScanInfo scan in SimpleProgression(components.Length))
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool dcScan = scan.Ss == 0;
            JpegEncodeComponent[] scanComponents = new JpegEncodeComponent[scan.Components.Length];
            int[] tables = new int[scan.Components.Length];
            for (int i = 0; i < scanComponents.Length; i++)
            {
                scanComponents[i] = components[scan.Components[i]];
                tables[i] = dcScan ? scanComponents[i].DcTable : scanComponents[i].AcTable;
            }

            var derived = new HuffmanScanEncoder.DerivedTable?[tableCount];
            if (!dcScan || scan.Ah == 0)
            {
                long[][] counts = new long[tableCount][];
                for (int t = 0; t < tableCount; t++)
                    counts[t] = new long[257];
                var gather = HuffmanScanEncoder.ProgressiveScan.Gather(scan.Ss, scan.Se, scan.Ah, scan.Al, tables, counts);
                coefficients.ForEachScanBlock(scan.Components, imcuRows, new ScanVisitor(gather), cancellationToken);
                gather.Finish();
                foreach (int t in tables)
                {
                    if (derived[t] is not null)
                        continue;
                    JpegHuffmanTable table = Optimal(counts[t]);
                    markers.WriteDht(t, ac: !dcScan, table);
                    derived[t] = HuffmanScanEncoder.Derive(table, dc: dcScan);
                }
            }

            markers.WriteSos(scanComponents, scan.Ss, scan.Se, scan.Ah, scan.Al);
            var bits = new MsbBitWriter(written, ByteStuffing.Jpeg);
            var encoder = HuffmanScanEncoder.ProgressiveScan.Write(scan.Ss, scan.Se, scan.Ah, scan.Al, tables, derived, bits);
            coefficients.ForEachScanBlock(scan.Components, imcuRows, new ScanVisitor(encoder), cancellationToken);
            encoder.Finish();
        }
    }

    private readonly record struct ProgressiveScanInfo(int[] Components, int Ss, int Se, int Ah, int Al);

    // jcmarker.c write_scan_header for a sequential Huffman scan: each component's DC then AC table, once each.
    private static void WriteScanHeader(
        JpegMarkerWriter markers,
        JpegEncodeComponent[] components,
        JpegHuffmanTable[] dcTables,
        JpegHuffmanTable[] acTables
    )
    {
        bool[] dcSent = new bool[dcTables.Length];
        bool[] acSent = new bool[acTables.Length];
        foreach (var component in components)
        {
            if (!dcSent[component.DcTable])
            {
                markers.WriteDht(component.DcTable, ac: false, dcTables[component.DcTable]);
                dcSent[component.DcTable] = true;
            }
            if (!acSent[component.AcTable])
            {
                markers.WriteDht(component.AcTable, ac: true, acTables[component.AcTable]);
                acSent[component.AcTable] = true;
            }
        }
        markers.WriteSos(components, ss: 0, se: 63, ah: 0, al: 0);
    }

    // The downsampled samples of one iMCU row per component, V * 8 rows of SampleWidth each: jccolor.c's conversion,
    // jcprepct.c's bottom expansion of the conversion buffer and of the output, and jcsample.c's downsamplers, which
    // extend each row to whole blocks by repeating its last sample.
    private sealed class SampleSource
    {
        private readonly PixelBuffer _buffer;
        private readonly RgbLayout _layout;
        private readonly int _maxV;
        private readonly byte[][][] _colorRows;

        public SampleSource(PixelBuffer buffer, ChromaSubsampling subsampling)
        {
            _buffer = buffer;
            PixelFormat format = buffer.Format;
            Gray = format == PixelFormat.Gray8;
            _layout =
                format == PixelFormat.Rgba8 ? RgbLayout.Rgba
                : format == PixelFormat.Bgra8 ? RgbLayout.Bgra
                : RgbLayout.Rgb;
            int width = buffer.Width,
                height = buffer.Height;
            if (Gray)
            {
                _maxV = 1;
                Components = [new JpegEncodeComponent(1, 1, 1, 0, 1, 1, width, height)];
            }
            else
            {
                (int h, int v) = subsampling switch
                {
                    ChromaSubsampling.Y444 => (1, 1),
                    ChromaSubsampling.Y422 => (2, 1),
                    ChromaSubsampling.Y420 => (2, 2),
                    _ => throw new ArgumentOutOfRangeException(nameof(subsampling), subsampling, "Unknown chroma subsampling."),
                };
                _maxV = v;
                Components =
                [
                    new JpegEncodeComponent(1, h, v, 0, h, v, width, height),
                    new JpegEncodeComponent(2, 1, 1, 1, h, v, width, height),
                    new JpegEncodeComponent(3, 1, 1, 1, h, v, width, height),
                ];
            }
            ImcuRows = (height + (_maxV * 8) - 1) / (_maxV * 8);
            Samples = new byte[Components.Length][];
            _colorRows = new byte[Components.Length][][];
            for (int ci = 0; ci < Components.Length; ci++)
            {
                var component = Components[ci];
                Samples[ci] = new byte[component.V * 8 * component.SampleWidth];
                _colorRows[ci] = new byte[_maxV][];
                for (int r = 0; r < _maxV; r++)
                    _colorRows[ci][r] = new byte[width];
            }
        }

        public bool Gray { get; }
        public JpegEncodeComponent[] Components { get; }
        public int ImcuRows { get; }
        public byte[][] Samples { get; }

        public void Fill(int imcuRow)
        {
            int width = _buffer.Width,
                height = _buffer.Height;
            for (int group = 0; group < 8; group++)
            {
                int y = ((imcuRow * 8) + group) * _maxV;
                if (y >= height)
                {
                    for (int ci = 0; ci < Components.Length; ci++)
                        RepeatLastRow(ci, group * Components[ci].V);
                    return;
                }
                for (int r = 0; r < _maxV; r++)
                    Convert(Math.Min(y + r, height - 1), r, width);
                for (int ci = 0; ci < Components.Length; ci++)
                    Downsample(ci, group, width);
            }
        }

        private void Convert(int y, int r, int width)
        {
            ReadOnlySpan<byte> row = _buffer.GetRow(0, y);
            if (Gray)
                row[..width].CopyTo(_colorRows[0][r]);
            else
                JpegColor.RgbToYCbCr(row, width, _layout, _colorRows[0][r], _colorRows[1][r], _colorRows[2][r]);
        }

        private void Downsample(int ci, int group, int width)
        {
            var component = Components[ci];
            int sampleWidth = component.SampleWidth;
            byte[] samples = Samples[ci];
            int horizontal = Components[0].H / component.H;
            int vertical = _maxV / component.V;
            for (int r = 0; r < component.V; r++)
            {
                Span<byte> output = samples.AsSpan(((group * component.V) + r) * sampleWidth, sampleWidth);
                switch (horizontal, vertical)
                {
                    case (1, 1):
                        byte[] input = _colorRows[ci][r];
                        input.AsSpan(0, width).CopyTo(output);
                        output[width..].Fill(input[width - 1]);
                        break;
                    case (2, 1):
                        JpegResample.DownsampleH2V1(_colorRows[ci][r].AsSpan(0, width), sampleWidth, output);
                        break;
                    case (2, 2):
                        JpegResample.DownsampleH2V2(
                            _colorRows[ci][2 * r].AsSpan(0, width),
                            _colorRows[ci][(2 * r) + 1].AsSpan(0, width),
                            sampleWidth,
                            output
                        );
                        break;
                    default:
                        throw new InvalidOperationException($"No downsampler for factors {horizontal}x{vertical}.");
                }
            }
        }

        private void RepeatLastRow(int ci, int firstRow)
        {
            int sampleWidth = Components[ci].SampleWidth;
            byte[] samples = Samples[ci];
            ReadOnlySpan<byte> last = samples.AsSpan((firstRow - 1) * sampleWidth, sampleWidth);
            for (int row = firstRow; row < Components[ci].V * 8; row++)
                last.CopyTo(samples.AsSpan(row * sampleWidth, sampleWidth));
        }
    }

    // A struct, so that the loops over the blocks are compiled for each and call nothing through a delegate.
    private interface IBlockVisitor
    {
        void Visit(int component, ReadOnlySpan<short> block);
    }

    private readonly struct BlockWriter(
        MsbBitWriter bits,
        JpegEncodeComponent[] components,
        HuffmanScanEncoder.DerivedTable[] dc,
        HuffmanScanEncoder.DerivedTable[] ac
    ) : IBlockVisitor
    {
        private readonly int[] _lastDc = new int[components.Length];

        public void Visit(int component, ReadOnlySpan<short> block)
        {
            JpegEncodeComponent tables = components[component];
            HuffmanScanEncoder.EncodeBlock(bits, block, _lastDc[component], dc[tables.DcTable], ac[tables.AcTable]);
            _lastDc[component] = block[0];
        }
    }

    private readonly struct BlockCounter(JpegEncodeComponent[] components, long[][] dcCounts, long[][] acCounts) : IBlockVisitor
    {
        private readonly int[] _lastDc = new int[components.Length];

        public void Visit(int component, ReadOnlySpan<short> block)
        {
            JpegEncodeComponent tables = components[component];
            HuffmanScanEncoder.CountBlock(block, _lastDc[component], dcCounts[tables.DcTable], acCounts[tables.AcTable]);
            _lastDc[component] = block[0];
        }
    }

    private readonly struct ScanVisitor(HuffmanScanEncoder.ProgressiveScan scan) : IBlockVisitor
    {
        public void Visit(int component, ReadOnlySpan<short> block) => scan.EncodeBlock(component, block);
    }

    // Quantized coefficient blocks in natural order, BlocksAcross per block row, for the iMCU rows held: one for a
    // single-pass encode, all of them when a statistics pass reads them first.
    private sealed class CoefficientRows
    {
        private readonly JpegEncodeComponent[] _components;
        private readonly short[][][] _rows;

        public CoefficientRows(JpegEncodeComponent[] components, int imcuRowsHeld)
        {
            _components = components;
            _rows = new short[components.Length][][];
            for (int ci = 0; ci < components.Length; ci++)
            {
                var component = components[ci];
                _rows[ci] = new short[component.V * imcuRowsHeld][];
                for (int r = 0; r < _rows[ci].Length; r++)
                    _rows[ci][r] = new short[component.BlocksAcross * 64];
            }
        }

        // jccoefct.c compress_first_pass: the DCT of every real block of the iMCU row, then the dummy blocks.
        public void Compute(int imcuRow, int imcuRows, SampleSource source, JpegQuantizer[] quantizers)
        {
            bool lastRow = imcuRow == imcuRows - 1;
            for (int ci = 0; ci < _components.Length; ci++)
            {
                var component = _components[ci];
                JpegQuantizer quantizer = quantizers[component.QuantTable];
                byte[] samples = source.Samples[ci];
                int sampleWidth = component.SampleWidth;
                int realRows = component.V;
                if (lastRow && component.HeightInBlocks % component.V != 0)
                    realRows = component.HeightInBlocks % component.V;
                for (int blockRow = 0; blockRow < realRows; blockRow++)
                {
                    Span<short> row = Row(ci, (imcuRow * component.V) + blockRow);
                    for (int bx = 0; bx < component.WidthInBlocks; bx++)
                    {
                        JpegFdct.Transform(
                            samples.AsSpan((blockRow * 8 * sampleWidth) + (bx * 8)),
                            sampleWidth,
                            quantizer,
                            row.Slice(bx * 64, 64)
                        );
                    }
                    for (int bx = component.WidthInBlocks; bx < component.BlocksAcross; bx++)
                    {
                        Span<short> block = row.Slice(bx * 64, 64);
                        block.Clear();
                        block[0] = row[(bx - 1) * 64];
                    }
                }
                for (int blockRow = realRows; blockRow < component.V; blockRow++)
                {
                    Span<short> row = Row(ci, (imcuRow * component.V) + blockRow);
                    ReadOnlySpan<short> above = Row(ci, (imcuRow * component.V) + blockRow - 1);
                    row.Clear();
                    for (int mcu = 0; mcu < component.BlocksAcross; mcu += component.H)
                    {
                        short lastDc = above[(mcu + component.H - 1) * 64];
                        for (int bi = 0; bi < component.H; bi++)
                            row[(mcu + bi) * 64] = lastDc;
                    }
                }
            }
        }

        /// <summary>Puts every block into zigzag order, for scans that read each several times.</summary>
        public void ToZigzag()
        {
            foreach (short[][] component in _rows)
            foreach (short[] row in component)
                for (int at = 0; at < row.Length; at += 64)
                    HuffmanScanEncoder.ToZigzag(row.AsSpan(at, 64));
        }

        // The blocks of one iMCU row in scan order: MCU by MCU, each component's V rows of H blocks, for an
        // interleaved scan; block by block for a single component.
        public void ForEachBlock<TVisitor>(int imcuRow, TVisitor visitor)
            where TVisitor : struct, IBlockVisitor
        {
            if (_components.Length == 1)
            {
                var component = _components[0];
                for (int blockRow = 0; blockRow < component.V; blockRow++)
                {
                    ReadOnlySpan<short> row = Row(0, (imcuRow * component.V) + blockRow);
                    for (int bx = 0; bx < component.WidthInBlocks; bx++)
                        visitor.Visit(0, row.Slice(bx * 64, 64));
                }
                return;
            }
            int mcus = _components[0].BlocksAcross / _components[0].H;
            for (int mcu = 0; mcu < mcus; mcu++)
            {
                for (int ci = 0; ci < _components.Length; ci++)
                {
                    var component = _components[ci];
                    for (int y = 0; y < component.V; y++)
                    {
                        ReadOnlySpan<short> row = Row(ci, (imcuRow * component.V) + y);
                        for (int x = 0; x < component.H; x++)
                            visitor.Visit(ci, row.Slice(((mcu * component.H) + x) * 64, 64));
                    }
                }
            }
        }

        // The blocks of one scan over the whole image: interleaved MCUs, dummy blocks included, for several components;
        // only the real blocks, row by row, for one (jcmaster.c per_scan_setup and jccoefct.c compress_output). The
        // visitor gets each block's index among the scan's components.
        public void ForEachScanBlock<TVisitor>(
            int[] scanComponents,
            int imcuRows,
            TVisitor visitor,
            CancellationToken cancellationToken
        )
            where TVisitor : struct, IBlockVisitor
        {
            if (scanComponents.Length == 1)
            {
                int ci = scanComponents[0];
                var component = _components[ci];
                for (int blockRow = 0; blockRow < component.HeightInBlocks; blockRow++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ReadOnlySpan<short> row = Row(ci, blockRow);
                    for (int bx = 0; bx < component.WidthInBlocks; bx++)
                        visitor.Visit(0, row.Slice(bx * 64, 64));
                }
                return;
            }
            int mcus = _components[scanComponents[0]].BlocksAcross / _components[scanComponents[0]].H;
            for (int imcuRow = 0; imcuRow < imcuRows; imcuRow++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (int mcu = 0; mcu < mcus; mcu++)
                {
                    for (int i = 0; i < scanComponents.Length; i++)
                    {
                        int ci = scanComponents[i];
                        var component = _components[ci];
                        for (int y = 0; y < component.V; y++)
                        {
                            ReadOnlySpan<short> row = Row(ci, (imcuRow * component.V) + y);
                            for (int x = 0; x < component.H; x++)
                                visitor.Visit(i, row.Slice(((mcu * component.H) + x) * 64, 64));
                        }
                    }
                }
            }
        }

        private Span<short> Row(int ci, int blockRow)
        {
            short[][] rows = _rows[ci];
            return rows[blockRow % rows.Length];
        }
    }
}
