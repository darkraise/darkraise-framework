// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdhuff.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.IO.Bits;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>
/// Decodes the Huffman-coded scans of a DCT frame into <see cref="JpegDecodeState.Coefficients"/> as libjpeg's
/// <c>decode_mcu</c> does: raw quantized coefficients, DC predicted per component, restart markers resetting the
/// predictions. Once the data runs out (a marker, or the end of the file), the reader supplies zero bits for the MCU in
/// progress and every later MCU of the restart interval is left zero. A restart marker out of place is recovered from as
/// <c>jdmarker.c</c> recovers.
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
    private const int SkipCheckInterval = 4096;
    private const int Sof0 = 0xC0;
    private const int Eoi = 0xD9;

    /// <summary>Decodes one sequential scan, leaving <see cref="JpegDecodeState.Position"/> just past its entropy data.</summary>
    /// <exception cref="MalformedFileException">A table the scan names is missing or invalid.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled; it is checked once per MCU row.</exception>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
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

        // start_pass_huff_decoder: progressive parameters on a sequential scan are a warning, as some baseline files have
        // zeros there.
        if (scan.Ss != 0 || scan.Se != 63 || scan.Ah != 0 || scan.Al != 0)
            state.Warnings.Corrupt("Invalid SOS parameters for sequential JPEG.");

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
                    segmentStart = ReadRestartMarker(
                        state,
                        segmentStart + reader.BytePosition,
                        cancellationToken,
                        out bool markerLeft
                    );
                    reader = new MsbBitReader(state.Input.AsSpan(segmentStart), ByteStuffing.Jpeg);
                    lastDc.Clear();
                    restartsToGo = interval;
                    // Left against a marker, the next segment is empty: the flag stays as it was.
                    if (!markerLeft)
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
                            MemoryMarshal.Cast<short, Coefficients>(block)[0] = default;
                            if (!skip)
                                DecodeBlock(ref reader, dcTables[i], acTables[i], ref lastDc[i], block);
                        }
                    }
                }
                if (!insufficient && reader.OverrunBits > 0)
                {
                    insufficient = true;
                    HitMarker(state, reader.Marker);
                }
                ReportBadCodes(state, dcTables);
                ReportBadCodes(state, acTables);
                if (interval != 0)
                    restartsToGo--;
            }
        }
        state.Position = segmentStart + reader.BytePosition;
    }

    // jpeg_fill_bit_buffer needing bits past the end of the segment: JWRN_HIT_MARKER, or at the end of the file, the
    // virtual EOI the source manager inserted there.
    internal static void HitMarker(JpegDecodeState state, int marker)
    {
        if (marker < 0)
            state.Warnings.InputEnded();
        else
            state.Warnings.Corrupt("Corrupt JPEG data: premature end of data segment.");
    }

    internal static void ReportBadCodes(JpegDecodeState state, JpegHuffmanDerivedTable?[] tables)
    {
        foreach (JpegHuffmanDerivedTable? table in tables)
        {
            if (table is null || !table.BadCode)
                continue;
            table.BadCode = false;
            state.Warnings.Corrupt("Corrupt JPEG data: bad Huffman code.");
        }
    }

    // decode_mcu_slow for one block: the DC difference added to the component's prediction, then the AC run/size symbols.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void DecodeBlock(
        ref MsbBitReader reader,
        JpegHuffmanDerivedTable dcTable,
        JpegHuffmanDerivedTable acTable,
        ref int lastDc,
        Span<short> block
    )
    {
        ulong entry;
        int s = 0;
        int k = 0;
        ulong bits = 0;
        int count = 0;
        // Every step takes at most 26 bits, so that a window of 32 always holds a whole one.
        if (reader.TryFill32())
        {
            reader.Take(out bits, out count);
            entry = dcTable.Fast((uint)(bits >> 32));
            if (entry != 0)
            {
                s = Value((uint)(bits >> 32), entry);
                bits <<= (byte)entry;
                count -= (byte)entry;
                k = 1;
            }
        }
        if (k == 0)
        {
            s = dcTable.Decode(ref reader);
            if (s != 0)
                s = Extend((int)reader.Read(s), s);
            reader.Take(out bits, out count);
        }
        // Repeated differences of +-2047 in a malformed file grow the prediction past int; libjpeg lets it wrap.
        lastDc = unchecked(lastDc + s);
        block[0] = unchecked((short)lastDc);

        ref short coefficients = ref MemoryMarshal.GetReference(block);
        ref byte naturalOrder = ref MemoryMarshal.GetReference(NaturalOrder);
        for (k = 1; k < 64; k++)
        {
            if (count < 32)
            {
                reader.PutBack(bits, count);
                reader.TryFill32();
                reader.Take(out bits, out count);
            }
            entry = count < 32 ? 0 : acTable.Fast((uint)(bits >> 32));
            if (entry != 0)
            {
                uint window = (uint)(bits >> 32);
                bits <<= (byte)entry;
                count -= (byte)entry;
                k += (int)(entry >> 20) & 15;
                if (((entry >> 16) & 15) != 0)
                {
                    // At most 63 + 15, which the table of positions holds.
                    Unsafe.Add(ref coefficients, (int)Unsafe.Add(ref naturalOrder, k)) = unchecked((short)Value(window, entry));
                    continue;
                }
                if (((entry >> 20) & 15) != 15)
                    break;
                continue;
            }

            reader.PutBack(bits, count);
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
                {
                    reader.Take(out bits, out count);
                    break;
                }
                k += 15;
            }
            reader.Take(out bits, out count);
        }
        reader.PutBack(bits, count);
    }

    // The value behind the symbol that an entry of JpegHuffmanDerivedTable.Fast was found for.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Value(uint window, ulong entry)
    {
        int value = (int)(entry >> 32);
        int size = (int)(entry >> 16) & 15;
        return value != 0 || size == 0 ? value : Extend((int)((window << (byte)(entry >> 8)) >> (32 - size)), size);
    }

    [InlineArray(64)]
    private struct Coefficients
    {
        private short _first;
    }

    // HUFF_EXTEND: the s-bit value x read as a signed magnitude category, so x + (-1 << s) + 1 when its top bit is 0. No
    // branch, since a coefficient's sign cannot be predicted.
    internal static int Extend(int x, int s) => x + (((x - (1 << (s - 1))) >> 31) & ((-1 << s) + 1));

    // read_restart_marker after process_restart, with jpeg_resync_to_restart when the marker found is not the RSTn
    // expected. The bits left in the reader are dropped and the next marker is found from where its data ended. Any other
    // marker takes libjpeg's recovery action by its distance from the one expected: 1 passes it, 2 scans on to the next
    // marker and decides again, 3 leaves it unread, so that the segment after it reads as empty and the marker is met
    // again at the next restart. Returns the offset where the next segment's data starts.
    internal static int ReadRestartMarker(
        JpegDecodeState state,
        int from,
        CancellationToken cancellationToken,
        out bool markerLeft
    )
    {
        int desired = state.NextRestart;
        (int marker, int at) = NextMarker(state, from, cancellationToken);
        int resume = at + 2;
        markerLeft = false;
        if (marker != RestartMarker0 + desired)
        {
            state.Warnings.Corrupt($"Corrupt JPEG data: found marker 0x{marker:x2} instead of RST{desired}.");
            while (true)
            {
                int action = ResyncAction(marker, desired);
                if (action == 2)
                {
                    // Each search starts its own byte count, so a run of invalid markers two bytes apart is checked here.
                    cancellationToken.ThrowIfCancellationRequested();
                    (marker, at) = NextMarker(state, at + 2, cancellationToken);
                    continue;
                }
                markerLeft = action == 3;
                resume = markerLeft ? at : at + 2;
                break;
            }
        }
        state.NextRestart = (desired + 1) & 7;
        return resume;
    }

    // jpeg_resync_to_restart's choice: 2 for an invalid marker or one of the two restarts before the one desired, 3 for
    // any other non-restart marker or one of the next two restarts, 1 for the rest.
    private static int ResyncAction(int marker, int desired)
    {
        if (marker < Sof0)
            return 2;
        if (marker is < RestartMarker0 or > RestartMarker0 + 7)
            return 3;
        int distance = (marker - RestartMarker0 - desired) & 7;
        return distance switch
        {
            1 or 2 => 3,
            6 or 7 => 2,
            _ => 1,
        };
    }

    /// <summary>
    /// <c>next_marker</c> over the entropy data from <paramref name="from"/>: non-FF bytes and stuffed FF 00 pairs before
    /// the marker are discarded, with a corrupt-data warning, and fill FFs are not. The end of the file reads as the EOI
    /// marker libjpeg's source manager inserts there, at the file's length. The token is checked every
    /// <see cref="SkipCheckInterval"/> bytes scanned, fill FFs included, so a long run of garbage stays cancellable.
    /// </summary>
    /// <returns>The marker code and the offset of the FF just before it.</returns>
    internal static (int Marker, int At) NextMarker(JpegDecodeState state, int from, CancellationToken cancellationToken)
    {
        byte[] input = state.Input;
        int at = from;
        long discarded = 0;
        long checkAt = (long)from + SkipCheckInterval;
        int marker;
        while (true)
        {
            while (at < input.Length && input[at] != 0xFF)
            {
                at++;
                discarded++;
                if (at >= checkAt)
                    checkAt = Check(at, cancellationToken);
            }
            int next = at + 1;
            while (next < input.Length && input[next] == 0xFF)
            {
                next++;
                if (next >= checkAt)
                    checkAt = Check(next, cancellationToken);
            }
            if (next >= input.Length)
            {
                state.Warnings.InputEnded();
                marker = Eoi;
                at = input.Length;
                break;
            }
            if (input[next] != 0)
            {
                marker = input[next];
                at = next - 1;
                break;
            }
            discarded += 2;
            at = next + 1;
            if (at >= checkAt)
                checkAt = Check(at, cancellationToken);
        }
        if (discarded > 0)
            state.Warnings.Corrupt($"Corrupt JPEG data: {discarded} extraneous bytes before marker 0x{marker:x2}.");
        return (marker, at);

        static long Check(int position, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return (long)position + SkipCheckInterval;
        }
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
