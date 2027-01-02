// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdphuff.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.IO.Bits;

namespace Darkraise.Imaging.Codecs.Jpeg;

internal static partial class HuffmanScanDecoder
{
    /// <summary>
    /// Decodes one progressive scan into the coefficients earlier scans left in <see cref="JpegDecodeState.Coefficients"/>,
    /// as <c>jdphuff.c</c>'s <c>decode_mcu_DC_first</c>, <c>decode_mcu_AC_first</c>, <c>decode_mcu_DC_refine</c> and
    /// <c>decode_mcu_AC_refine</c> do; the sink's blocks start zero and keep their values between scans. Leaves
    /// <see cref="JpegDecodeState.Position"/> just past the scan's entropy data. Once the data runs out, later MCUs of the
    /// restart interval are left as they are.
    /// </summary>
    /// <exception cref="MalformedFileException">A table the scan names is missing or invalid, or a DC value overflows.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled; it is checked once per MCU row.</exception>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void DecodeProgressiveScan(JpegScan scan, JpegDecodeState state, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(state);
        JpegHeaders headers = state.Headers;
        JpegFrame frame = headers.Frame;
        int count = scan.Components.Length;
        long sosOffset = scan.DataOffset - 8 - (2 * count);
        bool dcBand = scan.Ss == 0;
        bool refine = scan.Ah != 0;

        // start_pass_phuff_decoder: a DC refinement needs no table, an AC scan has one component and one table.
        var tables = new JpegHuffmanDerivedTable[count];
        for (int i = 0; i < count; i++)
        {
            if (!dcBand)
                tables[i] = Derive(headers.HuffmanAc, scan.AcTable[i], isDc: false, lossless: false, sosOffset);
            else if (!refine)
                tables[i] = Derive(headers.HuffmanDc, scan.DcTable[i], isDc: true, lossless: false, sosOffset);
        }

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
        int eobRun = 0;
        bool insufficient = false;
        IJpegCoefficientSink sink = state.Coefficients;

        for (int mcuRow = 0; mcuRow < mcuRows; mcuRow++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            JpegTestHooks.OnMcuRow?.Invoke("progressive");
            for (int mcuColumn = 0; mcuColumn < mcusPerRow; mcuColumn++)
            {
                // consume_data, before the MCU (and so before its restart): the row of the last MCU started with data left.
                if (!insufficient)
                    state.LastGoodMcuRow = interleaved ? mcuRow : mcuRow / scan.Components[0].V;

                // process_restart: the predictions and the EOB run start again, and so does the data.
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
                    eobRun = 0;
                    restartsToGo = interval;
                    if (!markerLeft)
                        insufficient = false;
                }

                if (!dcBand)
                {
                    if (!insufficient)
                    {
                        Span<short> block = sink.Block(scan.Components[0].Index, mcuRow, mcuColumn);
                        if (refine)
                            AcRefine(ref reader, tables[0], scan.Ss, scan.Se, scan.Al, ref eobRun, block);
                        else
                            AcFirst(ref reader, tables[0], scan.Ss, scan.Se, scan.Al, ref eobRun, block);
                    }
                }
                // A DC refinement reads its bits even past the data: zero bits change nothing.
                else if (refine || !insufficient)
                {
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
                                if (refine)
                                {
                                    if (reader.Read(1) != 0)
                                        block[0] = unchecked((short)((ushort)block[0] | (1 << scan.Al)));
                                }
                                else
                                {
                                    DcFirst(ref reader, tables[i], scan.Al, ref lastDc[i], block, segmentStart);
                                }
                            }
                        }
                    }
                }
                if (!insufficient && reader.OverrunBits > 0)
                {
                    insufficient = true;
                    HitMarker(state, reader.Marker);
                }
                ReportBadCodes(state, tables);
                if (interval != 0)
                    restartsToGo--;
            }
        }
        state.Position = segmentStart + reader.BytePosition;
    }

    // decode_mcu_DC_first for one block: the difference added to the prediction, shifted left by Al.
    private static void DcFirst(
        ref MsbBitReader reader,
        JpegHuffmanDerivedTable table,
        int al,
        ref int lastDc,
        Span<short> block,
        int segmentStart
    )
    {
        int s = table.Decode(ref reader);
        if (s != 0)
            s = Extend((int)reader.Read(s), s);
        if ((lastDc >= 0 && s > int.MaxValue - lastDc) || (lastDc < 0 && s < int.MinValue - lastDc))
            throw new MalformedFileException(
                $"entropy data at offset {segmentStart + reader.BytePosition}: a DC coefficient is out of range."
            );
        lastDc += s;
        block[0] = unchecked((short)(lastDc << al));
    }

    // decode_mcu_AC_first: one block's band, or one block of a pending EOB run.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void AcFirst(
        ref MsbBitReader reader,
        JpegHuffmanDerivedTable table,
        int ss,
        int se,
        int al,
        ref int eobRun,
        Span<short> block
    )
    {
        if (eobRun > 0)
        {
            eobRun--;
            return;
        }
        for (int k = ss; k <= se; k++)
        {
            uint window = reader.Peek(32);
            ulong entry = table.Fast(window);
            if (((entry >> 16) & 15) != 0)
            {
                reader.Skip((byte)entry);
                k += (int)(entry >> 20) & 15;
                block[NaturalOrder[k]] = unchecked((short)(Value(window, entry) << al));
                continue;
            }

            int s = table.Decode(ref reader);
            int r = s >> 4;
            s &= 15;
            if (s != 0)
            {
                k += r;
                block[NaturalOrder[k]] = unchecked((short)(Extend((int)reader.Read(s), s) << al));
            }
            else if (r == 15)
            {
                k += 15;
            }
            else
            {
                // EOBr: a run of 2^r + appended bits bands, this one included.
                eobRun = 1 << r;
                if (r != 0)
                    eobRun += (int)reader.Read(r);
                eobRun--;
                break;
            }
        }
    }

    // decode_mcu_AC_refine: correction bits for coefficients already nonzero, and newly nonzero ones of magnitude 1 << Al.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void AcRefine(
        ref MsbBitReader reader,
        JpegHuffmanDerivedTable table,
        int ss,
        int se,
        int al,
        ref int eobRun,
        Span<short> block
    )
    {
        // The coefficients of the band that were nonzero before, by zigzag position.
        ulong older = HuffmanScanEncoder.NonZeroAc(block, 0) & (ulong.MaxValue >> (63 - se));
        int k = ss;
        if (eobRun == 0)
        {
            while (k <= se)
            {
                int s = table.Decode(ref reader);
                int r = s >> 4;
                s &= 15;
                if (s != 0)
                {
                    // The size of a new coefficient is always 1; libjpeg only warns when it is not.
                    if (s != 1)
                        table.BadCode = true;
                    s = reader.Read(1) != 0 ? 1 << al : -1 << al;
                }
                else if (r != 15)
                {
                    eobRun = 1 << r;
                    if (r != 0)
                        eobRun += (int)reader.Read(r);
                    break;
                }

                // Skip r zero-history coefficients, appending a correction bit to each nonzero one on the way.
                ulong zeros = ~older & (ulong.MaxValue << k) & (ulong.MaxValue >> (63 - se));
                for (; r > 0; r--)
                    zeros &= zeros - 1;
                int at = zeros == 0 ? se + 1 : BitOperations.TrailingZeroCount(zeros);
                ulong passed = at < 64 ? older & ((1UL << at) - 1) : older;
                Correct(ref reader, passed & (ulong.MaxValue << k), al, block);
                if (s != 0)
                    block[NaturalOrder[at]] = (short)s;
                k = at + 1;
            }
        }
        if (eobRun > 0)
        {
            if (k <= se)
                Correct(ref reader, older & (ulong.MaxValue << k), al, block);
            eobRun--;
        }
    }

    // A correction bit for each coefficient named. 1 raises its magnitude by 1 << Al, unless an earlier pass already did.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Correct(ref MsbBitReader reader, ulong coefficients, int al, Span<short> block)
    {
        while (coefficients != 0)
        {
            int count = Math.Min(BitOperations.PopCount(coefficients), 32);
            uint bits = reader.Read(count) << (32 - count);
            for (; count > 0; count--, bits <<= 1, coefficients &= coefficients - 1)
            {
                if (bits >> 31 == 0)
                    continue;
                ref short coefficient = ref block[NaturalOrder[BitOperations.TrailingZeroCount(coefficients)]];
                if ((coefficient & (1 << al)) == 0)
                    coefficient = unchecked((short)(coefficient + (coefficient >= 0 ? 1 << al : -1 << al)));
            }
        }
    }
}
