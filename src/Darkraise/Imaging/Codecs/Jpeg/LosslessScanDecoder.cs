// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdlossls.c, src/jddiffct.c and src/jdlhuff.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;
using Darkraise.IO.Bits;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>
/// Decodes the Huffman-coded scans of a lossless frame into <see cref="JpegDecodeState.Samples"/> as libjpeg's
/// <c>jdlhuff.c</c>, <c>jddiffct.c</c> and <c>jdlossls.c</c> do: the differences of one iMCU row, then each sample row
/// undifferenced with the scan's predictor and scaled by the point transform. The first row of a scan, and the first
/// row undifferenced after a restart, predicts from the left starting at 2^(P-Pt-1).
/// </summary>
internal static class LosslessScanDecoder
{
    /// <summary>Decodes one scan, leaving <see cref="JpegDecodeState.Position"/> just past its entropy data.</summary>
    /// <exception cref="MalformedFileException">A table the scan names is missing or invalid, or the restart interval is not a whole number of MCU rows.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled; it is checked once per MCU row.</exception>
    public static void DecodeScan(JpegScan scan, JpegDecodeState state, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(state);
        JpegHeaders headers = state.Headers;
        JpegFrame frame = headers.Frame;
        JpegSampleStore store = state.Samples;
        int count = scan.Components.Length;
        long sosOffset = scan.DataOffset - 8 - (2 * count);
        var tables = new JpegHuffmanDerivedTable[count];
        for (int i = 0; i < count; i++)
            tables[i] = HuffmanScanDecoder.Derive(headers.HuffmanDc, scan.DcTable[i], isDc: true, lossless: true, sosOffset);

        // An interleaved MCU holds H x V samples of each component; a single-component scan's MCU is one sample, and its
        // iMCU row is V rows of MCUs.
        bool interleaved = count > 1;
        int mcusPerRow = interleaved ? frame.McusPerLine : scan.Components[0].BlocksPerLine;
        int iMcuRows = frame.McuRows;
        int interval = headers.RestartInterval;
        if (interval % mcusPerRow != 0)
            throw new MalformedFileException(
                $"SOS at offset {sosOffset}: the restart interval {interval} is not a multiple of the {mcusPerRow} MCUs in an MCU row."
            );
        int restartRows = interval / mcusPerRow;
        int restartRowsToGo = restartRows;
        state.NextRestart = 0;

        var diff = new int[count][];
        var undiff = new int[count][];
        var firstRow = new bool[count];
        for (int i = 0; i < count; i++)
        {
            JpegComponent component = scan.Components[i];
            int width = interleaved ? mcusPerRow * component.H : mcusPerRow;
            diff[i] = new int[component.V * width];
            undiff[i] = new int[component.V * component.BlocksPerLine];
            firstRow[i] = true;
        }

        int segmentStart = (int)Math.Min(scan.DataOffset, state.Input.Length);
        var reader = new MsbBitReader(state.Input.AsSpan(segmentStart), ByteStuffing.Jpeg);
        bool insufficient = false;
        int precision = frame.Precision;
        int al = scan.Al;
        int mask = (1 << precision) - 1;

        for (int iMcuRow = 0; iMcuRow < iMcuRows; iMcuRow++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            JpegTestHooks.OnMcuRow?.Invoke("lossless");
            bool last = iMcuRow == iMcuRows - 1;
            int mcuRows =
                interleaved ? 1
                : last ? LastRowHeight(scan.Components[0])
                : scan.Components[0].V;

            for (int yOffset = 0; yOffset < mcuRows; yOffset++)
            {
                // process_restart: the bits left are dropped, and every component's next row is a first row again.
                if (interval != 0 && restartRowsToGo == 0)
                {
                    segmentStart = HuffmanScanDecoder.ReadRestartMarker(
                        state,
                        segmentStart + reader.BytePosition,
                        cancellationToken,
                        out bool markerLeft
                    );
                    reader = new MsbBitReader(state.Input.AsSpan(segmentStart), ByteStuffing.Jpeg);
                    if (!markerLeft)
                        insufficient = false;
                    firstRow.AsSpan().Fill(true);
                    restartRowsToGo = restartRows;
                }

                // decode_mcus: once the data has run out, each later MCU row is zero differences and a first row.
                if (insufficient)
                {
                    for (int i = 0; i < count; i++)
                    {
                        int rows = interleaved ? scan.Components[i].V : 1;
                        int width = diff[i].Length / scan.Components[i].V;
                        diff[i].AsSpan(yOffset * width, rows * width).Clear();
                    }
                    firstRow.AsSpan().Fill(true);
                }
                else
                {
                    for (int mcu = 0; mcu < mcusPerRow; mcu++)
                    {
                        for (int i = 0; i < count; i++)
                        {
                            JpegComponent component = scan.Components[i];
                            int h = interleaved ? component.H : 1;
                            int v = interleaved ? component.V : 1;
                            int width = diff[i].Length / component.V;
                            for (int y = 0; y < v; y++)
                            for (int x = 0; x < h; x++)
                                diff[i][((yOffset + y) * width) + (mcu * h) + x] = DecodeDifference(ref reader, tables[i]);
                        }
                    }
                    if (reader.OverrunBits > 0)
                    {
                        insufficient = true;
                        HuffmanScanDecoder.HitMarker(state, reader.Marker);
                    }
                    HuffmanScanDecoder.ReportBadCodes(state, tables);
                }
                if (interval != 0)
                    restartRowsToGo--;
            }

            for (int i = 0; i < count; i++)
            {
                JpegComponent component = scan.Components[i];
                int width = component.BlocksPerLine;
                int diffWidth = diff[i].Length / component.V;
                ushort[] plane = store.Planes[component.Index];
                int rows = last ? LastRowHeight(component) : component.V;
                for (int row = 0, prevRow = component.V - 1; row < rows; prevRow = row, row++)
                {
                    ReadOnlySpan<int> differences = diff[i].AsSpan(row * diffWidth, width);
                    ReadOnlySpan<int> previous = undiff[i].AsSpan(prevRow * width, width);
                    Span<int> current = undiff[i].AsSpan(row * width, width);
                    if (firstRow[i])
                    {
                        UndifferenceFirstRow(differences, current, 1 << (precision - al - 1));
                        firstRow[i] = false;
                    }
                    else
                    {
                        Undifference(scan.Ss, differences, previous, current);
                    }

                    // simple_upscale and noscale, kept to the frame's precision.
                    Span<ushort> output = plane.AsSpan((((iMcuRow * component.V) + row) * width), width);
                    for (int x = 0; x < width; x++)
                        output[x] = (ushort)((current[x] << al) & mask);
                }
            }
        }
        state.Position = segmentStart + reader.BytePosition;
    }

    // jdlhuff.c decode_mcus for one sample: category 16 is always 32768, with no extra bits.
    private static int DecodeDifference(ref MsbBitReader reader, JpegHuffmanDerivedTable table)
    {
        int s = table.Decode(ref reader);
        if (s == 0)
            return 0;
        if (s == 16)
            return 32768;
        int r = (int)reader.Read(s);
        return r < (1 << (s - 1)) ? r + (-1 << s) + 1 : r;
    }

    // last_row_height: the rows of the bottom iMCU row inside the component.
    private static int LastRowHeight(JpegComponent component)
    {
        int rows = component.BlockRows % component.V;
        return rows == 0 ? component.V : rows;
    }

    // jpeg_undifference_first_row (UNDIFFERENCE_1D): each sample predicted from the one to its left.
    private static void UndifferenceFirstRow(ReadOnlySpan<int> differences, Span<int> output, int initial)
    {
        int ra = (differences[0] + initial) & 0xFFFF;
        output[0] = ra;
        for (int x = 1; x < output.Length; x++)
        {
            ra = (differences[x] + ra) & 0xFFFF;
            output[x] = ra;
        }
    }

    // jpeg_undifference1-7 (UNDIFFERENCE_2D): the first sample predicted from the one above, the rest by the predictor.
    private static void Undifference(int predictor, ReadOnlySpan<int> differences, ReadOnlySpan<int> previous, Span<int> output)
    {
        int rb = previous[0];
        int ra = (differences[0] + rb) & 0xFFFF;
        output[0] = ra;
        for (int x = 1; x < output.Length; x++)
        {
            int rc = rb;
            rb = previous[x];
            int prediction = predictor switch
            {
                1 => ra,
                2 => rb,
                3 => rc,
                4 => ra + rb - rc,
                5 => ra + ((rb - rc) >> 1),
                6 => rb + ((ra - rc) >> 1),
                _ => (ra + rb) >> 1,
            };
            ra = (differences[x] + prediction) & 0xFFFF;
            output[x] = ra;
        }
    }
}

/// <summary>
/// The samples of a lossless frame, one plane per component at its own sampled size (<see cref="JpegComponent.BlocksPerLine"/>
/// by <see cref="JpegComponent.BlockRows"/>, a lossless data unit being one sample), filled scan by scan.
/// </summary>
internal sealed class JpegSampleStore
{
    private JpegSampleStore(ushort[][] planes) => Planes = planes;

    /// <summary>The planes, indexed like <see cref="JpegFrame.Components"/>.</summary>
    public ushort[][] Planes { get; }

    /// <summary>Allocates the planes of <paramref name="frame"/> once their size is checked against the limit.</summary>
    /// <exception cref="ImageLimitExceededException">
    /// The planes would pass <see cref="DecodeLimits.MaxDecompressedBytes"/>, or one of them <see cref="Array.MaxLength"/> samples.
    /// </exception>
    public static JpegSampleStore Create(JpegFrame frame, DecodeLimits limits)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(limits);
        long bytes = frame.Components.Sum(c => (long)c.BlocksPerLine * c.BlockRows * sizeof(ushort));
        if (bytes > limits.MaxDecompressedBytes)
            throw new ImageLimitExceededException(
                $"The JPEG's sample store needs {bytes} bytes; the limit is {limits.MaxDecompressedBytes}."
            );
        long largest = frame.Components.Max(c => (long)c.BlocksPerLine * c.BlockRows);
        if (largest > Array.MaxLength)
            throw new ImageLimitExceededException(
                $"A plane of the lossless JPEG has {largest} samples; the limit is {Array.MaxLength}."
            );
        return new JpegSampleStore([
            .. frame.Components.Select(c => AllocationHook.Allocate<ushort>((long)c.BlocksPerLine * c.BlockRows)),
        ]);
    }
}
