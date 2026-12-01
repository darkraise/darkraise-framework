// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdhuff.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO.Bits;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>
/// Decodes the Huffman-coded scans of a DCT frame into <see cref="JpegDecodeState.Coefficients"/> as libjpeg's
/// <c>decode_mcu</c> does: raw quantized coefficients, DC predicted per component, restart markers resetting the
/// predictions. Once the data runs out (a marker, or the end of the file), the reader supplies zero bits for the MCU in
/// progress and every later MCU of the restart interval is left zero.
/// </summary>
internal static partial class HuffmanScanDecoder
{
    // jpeg_natural_order: zigzag position to natural position, with 16 extra 63s so that a corrupt run past the end of a
    // block stores into position 63 instead of outside it.
    internal static ReadOnlySpan<byte> NaturalOrder =>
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

    private const int RestartMarker0 = 0xD0;

    /// <summary>Decodes one sequential scan, leaving <see cref="JpegDecodeState.Position"/> just past its entropy data.</summary>
    /// <exception cref="MalformedFileException">A table the scan names is missing or invalid, or a restart marker is not the one expected.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled; it is checked once per MCU row.</exception>
    public static void DecodeScan(JpegScan scan, JpegDecodeState state, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(state);
        JpegHeaders headers = state.Headers;
        JpegFrame frame = headers.Frame;
        int count = scan.Components.Length;
        long sosOffset = scan.DataOffset - 8 - (2 * count);
        var dcTables = new JpegHuffmanDerivedTable[count];
        var acTables = new JpegHuffmanDerivedTable[count];
        for (int i = 0; i < count; i++)
        {
            dcTables[i] = Derive(headers.HuffmanDc, scan.DcTable[i], isDc: true, frame.Lossless, sosOffset);
            acTables[i] = Derive(headers.HuffmanAc, scan.AcTable[i], isDc: false, frame.Lossless, sosOffset);
        }

        // A single-component scan is not interleaved: its MCU is one block and it covers only the component's own blocks.
        bool interleaved = count > 1;
        int mcusPerRow = interleaved ? frame.McusPerLine : scan.Components[0].BlocksPerLine;
        int mcuRows = interleaved ? frame.McuRows : scan.Components[0].BlockRows;
        int interval = headers.RestartInterval;
        int restartsToGo = interval;
        state.NextRestart = 0;

        int segmentStart = (int)Math.Min(scan.DataOffset, state.Input.Length);
        var reader = new MsbBitReader(state.Input.AsSpan(segmentStart), ByteStuffing.Jpeg);
        Span<int> lastDc = stackalloc int[count];
        lastDc.Clear();
        bool insufficient = false;
        IJpegCoefficientSink sink = state.Coefficients;

        for (int mcuRow = 0; mcuRow < mcuRows; mcuRow++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            JpegTestHooks.OnMcuRow?.Invoke("sequential");
            for (int mcuColumn = 0; mcuColumn < mcusPerRow; mcuColumn++)
            {
                if (interval != 0 && restartsToGo == 0)
                {
                    segmentStart = ReadRestartMarker(state, segmentStart + reader.BytePosition);
                    reader = new MsbBitReader(state.Input.AsSpan(segmentStart), ByteStuffing.Jpeg);
                    lastDc.Clear();
                    restartsToGo = interval;
                    insufficient = false;
                }

                bool skip = insufficient;
                for (int i = 0; i < count; i++)
                {
                    JpegComponent component = scan.Components[i];
                    int h = interleaved ? component.H : 1;
                    int v = interleaved ? component.V : 1;
                    for (int y = 0; y < v; y++)
                    {
                        for (int x = 0; x < h; x++)
                        {
                            Span<short> block = sink.Block(component.Index, (mcuRow * v) + y, (mcuColumn * h) + x);
                            block.Clear();
                            if (!skip)
                                DecodeBlock(ref reader, dcTables[i], acTables[i], ref lastDc[i], block);
                        }
                    }
                }
                if (reader.OverrunBits > 0)
                    insufficient = true;
                if (interval != 0)
                    restartsToGo--;
            }
        }
        state.Position = segmentStart + reader.BytePosition;
    }

    // decode_mcu_slow for one block: the DC difference added to the component's prediction, then the AC run/size symbols.
    private static void DecodeBlock(
        ref MsbBitReader reader,
        JpegHuffmanDerivedTable dcTable,
        JpegHuffmanDerivedTable acTable,
        ref int lastDc,
        Span<short> block
    )
    {
        int s = dcTable.Decode(ref reader);
        if (s != 0)
            s = Extend((int)reader.Read(s), s);
        // Repeated differences of +-2047 in a malformed file grow the prediction past int; libjpeg lets it wrap.
        lastDc = unchecked(lastDc + s);
        block[0] = unchecked((short)lastDc);

        for (int k = 1; k < 64; k++)
        {
            s = acTable.Decode(ref reader);
            int r = s >> 4;
            s &= 15;
            if (s != 0)
            {
                k += r;
                block[NaturalOrder[k]] = unchecked((short)Extend((int)reader.Read(s), s));
            }
            else
            {
                if (r != 15)
                    break;
                k += 15;
            }
        }
    }

    // HUFF_EXTEND: the s-bit value x read as a signed magnitude category.
    private static int Extend(int x, int s) => x < (1 << (s - 1)) ? x + (-1 << s) + 1 : x;

    // read_restart_marker after process_restart: the bits left in the reader are dropped, bytes before the next marker
    // skipped, and the marker must be the RSTn expected. Returns the offset of the data after it.
    internal static int ReadRestartMarker(JpegDecodeState state, int from)
    {
        byte[] input = state.Input;
        int at = from;
        int marker = -1;
        int markerAt = input.Length;
        while (at < input.Length)
        {
            if (input[at] != 0xFF)
            {
                at++;
                continue;
            }
            int next = at + 1;
            while (next < input.Length && input[next] == 0xFF)
                next++;
            if (next >= input.Length)
                break;
            if (input[next] == 0)
            {
                at = next + 1;
                continue;
            }
            marker = input[next];
            markerAt = next - 1;
            break;
        }

        int expected = RestartMarker0 + state.NextRestart;
        if (marker != expected)
        {
            string found = marker < 0 ? "the end of the file" : $"marker 0x{marker:X2}";
            throw new MalformedFileException(
                $"entropy data at offset {markerAt}: RST{state.NextRestart} was expected, {found} was found."
            );
        }
        state.NextRestart = (state.NextRestart + 1) & 7;
        return markerAt + 2;
    }

    internal static JpegHuffmanDerivedTable Derive(JpegHuffmanTable?[] slots, int slot, bool isDc, bool lossless, long sosOffset)
    {
        JpegHuffmanTable table =
            slots[slot]
            ?? throw new MalformedFileException(
                $"SOS at offset {sosOffset}: {(isDc ? "DC" : "AC")} Huffman table {slot} is not defined."
            );
        return JpegHuffmanDerivedTable.Create(table, isDc, lossless, slot, sosOffset);
    }
}
