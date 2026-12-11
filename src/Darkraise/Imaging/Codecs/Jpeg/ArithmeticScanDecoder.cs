// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdarith.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>
/// Decodes the arithmetic-coded scans of a DCT frame into <see cref="JpegDecodeState.Coefficients"/> as libjpeg's
/// <c>jdarith.c</c> does: sequential <c>decode_mcu</c>, and the progressive DC and AC first and refinement passes. Each
/// scan's statistics areas start zero and are zeroed again at each restart, with the DAC conditioning values of the tables
/// the scan names. Past a marker or the end of the file the decoder reads zero bytes; an invalid code (a magnitude or
/// spectral overflow) leaves the rest of the restart interval undecoded. A restart marker out of place is recovered from
/// as <c>jdmarker.c</c> recovers.
/// </summary>
internal static class ArithmeticScanDecoder
{
    private const int DcStatBins = 64;
    private const int AcStatBins = 256;

    // jinit_arith_decoder's fixed_bin: index 113 of the probability table, whose estimate never changes.
    private const byte FixedEstimate = 113;

    /// <summary>
    /// Decodes one scan, sequential or progressive as the frame says, into the coefficients earlier scans left in the
    /// sink, and leaves <see cref="JpegDecodeState.Position"/> where the marker after its entropy data can be found.
    /// </summary>
    /// <exception cref="OperationCanceledException">The token was cancelled; it is checked once per MCU row.</exception>
    public static void DecodeScan(JpegScan scan, JpegDecodeState state, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(state);
        JpegHeaders headers = state.Headers;
        JpegFrame frame = headers.Frame;
        JpegArithmeticConditioning conditioning = headers.ArithmeticConditioning;
        int count = scan.Components.Length;
        bool progressive = frame.Progressive;
        bool dcBand = scan.Ss == 0;
        bool refine = scan.Ah != 0;

        // start_pass: the statistics areas of the tables the scan uses, shared by components naming the same table.
        bool usesDc = !progressive || (dcBand && !refine);
        bool usesAc = !progressive || !dcBand;
        var dcStats = new byte[JpegArithmeticConditioning.Tables][];
        var acStats = new byte[JpegArithmeticConditioning.Tables][];
        for (int i = 0; i < count; i++)
        {
            if (usesDc)
                dcStats[scan.DcTable[i]] ??= new byte[DcStatBins];
            if (usesAc)
                acStats[scan.AcTable[i]] ??= new byte[AcStatBins];
        }

        bool interleaved = count > 1;
        int mcusPerRow = interleaved ? frame.McusPerLine : scan.Components[0].BlocksPerLine;
        int mcuRows = interleaved ? frame.McuRows : scan.Components[0].BlockRows;
        int interval = headers.RestartInterval;
        int restartsToGo = interval;
        state.NextRestart = 0;

        // start_pass: progressive parameters on a sequential scan are only a warning.
        if (!progressive && (scan.Ss != 0 || scan.Se != 63 || scan.Ah != 0 || scan.Al != 0))
            state.Warnings.Corrupt("Invalid SOS parameters for sequential JPEG.");

        int segmentStart = (int)Math.Min(scan.DataOffset, state.Input.Length);
        var decoder = new QmDecoder(state.Input.AsSpan(segmentStart));
        var context = new ScanContext(count);
        IJpegCoefficientSink sink = state.Coefficients;

        for (int mcuRow = 0; mcuRow < mcuRows; mcuRow++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            JpegTestHooks.OnMcuRow?.Invoke("arithmetic");
            for (int mcuColumn = 0; mcuColumn < mcusPerRow; mcuColumn++)
            {
                // consume_data: the arithmetic decoder never reports insufficient data.
                state.LastGoodMcuRow = interleaved ? mcuRow : mcuRow / scan.Components[0].V;

                if (interval != 0)
                {
                    if (restartsToGo == 0)
                    {
                        // process_restart: read_restart_marker, then every statistics area and prediction starts again.
                        // A marker left unread makes the segment after it zero data, which the decoder reads from it.
                        if (decoder.Overrun)
                            state.Warnings.InputEnded();
                        int from = segmentStart + decoder.Position - (decoder.Marker >= 0 ? 2 : 0);
                        segmentStart = HuffmanScanDecoder.ReadRestartMarker(state, from, cancellationToken, out _);
                        decoder = new QmDecoder(state.Input.AsSpan(segmentStart));
                        for (int i = 0; i < count; i++)
                        {
                            if (usesDc)
                            {
                                Array.Clear(dcStats[scan.DcTable[i]]);
                                context.LastDc[i] = 0;
                                context.DcContext[i] = 0;
                            }
                            if (usesAc)
                                Array.Clear(acStats[scan.AcTable[i]]);
                        }
                        context.Invalid = false;
                        restartsToGo = interval;
                    }
                    restartsToGo--;
                }

                if (progressive && !dcBand)
                {
                    if (context.Invalid)
                        continue;
                    Span<short> block = sink.Block(scan.Components[0].Index, mcuRow, mcuColumn);
                    byte[] stats = acStats[scan.AcTable[0]];
                    int kx = conditioning.AcK[scan.AcTable[0]];
                    if (refine)
                        AcRefine(ref decoder, stats, scan, block, context, state);
                    else
                        AcFirst(ref decoder, stats, kx, scan, block, context, state);
                    continue;
                }

                // An invalid code stops a DC first pass until the next restart; a sequential MCU still starts zero, as
                // decompress_onepass zeroes it, and decode_mcu_DC_refine has no invalid-code state at all.
                if (context.Invalid && progressive && !refine)
                    continue;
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
                            if (!progressive)
                            {
                                block.Clear();
                                if (!context.Invalid)
                                    SequentialBlock(ref decoder, dcStats, acStats, conditioning, scan, i, block, context, state);
                            }
                            else if (refine)
                            {
                                byte fixedBin = FixedEstimate;
                                if (decoder.Decode(ref fixedBin) != 0)
                                    block[0] = unchecked((short)((ushort)block[0] | (1 << scan.Al)));
                            }
                            else if (!context.Invalid)
                            {
                                int tbl = scan.DcTable[i];
                                if (DecodeDc(ref decoder, dcStats[tbl], conditioning, tbl, i, context, state))
                                    block[0] = unchecked((short)(context.LastDc[i] << scan.Al));
                            }
                        }
                    }
                }
            }
        }

        // The decoder reads ahead lazily; the marker after the data is found from where it stopped.
        if (decoder.Overrun)
            state.Warnings.InputEnded();
        state.Position = segmentStart + decoder.Position - (decoder.Marker >= 0 ? 2 : 0);
    }

    // decode_mcu for one block: the DC difference, then the AC coefficients up to the end-of-block decision.
    private static void SequentialBlock(
        ref QmDecoder decoder,
        byte[][] dcStats,
        byte[][] acStats,
        JpegArithmeticConditioning conditioning,
        JpegScan scan,
        int ci,
        Span<short> block,
        ScanContext context,
        JpegDecodeState state
    )
    {
        int dcTable = scan.DcTable[ci];
        if (!DecodeDc(ref decoder, dcStats[dcTable], conditioning, dcTable, ci, context, state))
            return;
        block[0] = unchecked((short)context.LastDc[ci]);

        int acTable = scan.AcTable[ci];
        DecodeAc(ref decoder, acStats[acTable], conditioning.AcK[acTable], 1, 63, 0, block, context, state);
    }

    // Figures F.19 to F.24 for a DC difference: decision, sign, magnitude category and bits, with the conditioning
    // category of the next difference chosen from DAC's L and U. Returns false on a magnitude overflow.
    private static bool DecodeDc(
        ref QmDecoder decoder,
        byte[] stats,
        JpegArithmeticConditioning conditioning,
        int tbl,
        int ci,
        ScanContext context,
        JpegDecodeState state
    )
    {
        int st = context.DcContext[ci];
        if (decoder.Decode(ref stats[st]) == 0)
        {
            context.DcContext[ci] = 0;
            return true;
        }

        int sign = decoder.Decode(ref stats[st + 1]);
        st += 2 + sign;
        int m = decoder.Decode(ref stats[st]);
        if (m != 0)
        {
            st = 20; // Table F.4: X1
            while (decoder.Decode(ref stats[st]) != 0)
            {
                if ((m <<= 1) == 0x8000)
                    return Invalid(context, state, decoder.Overrun);
                st++;
            }
        }

        if (m < (int)((1L << conditioning.DcL[tbl]) >> 1))
            context.DcContext[ci] = 0;
        else if (m > (int)((1L << conditioning.DcU[tbl]) >> 1))
            context.DcContext[ci] = 12 + (sign * 4);
        else
            context.DcContext[ci] = 4 + (sign * 4);

        int v = m;
        st += 14;
        while ((m >>= 1) != 0)
            if (decoder.Decode(ref stats[st]) != 0)
                v |= m;
        v += 1;
        if (sign != 0)
            v = -v;
        context.LastDc[ci] = (context.LastDc[ci] + v) & 0xFFFF;
        return true;
    }

    // decode_mcu_AC_first: the band's coefficients scaled by Al.
    private static void AcFirst(
        ref QmDecoder decoder,
        byte[] stats,
        int kx,
        JpegScan scan,
        Span<short> block,
        ScanContext context,
        JpegDecodeState state
    ) => DecodeAc(ref decoder, stats, kx, scan.Ss, scan.Se, scan.Al, block, context, state);

    // Figure F.20 over coefficients ss..se: an end-of-block decision before each run of zeros, then sign, magnitude
    // category (its second statistics area chosen by DAC's Kx) and bits, stored shifted left by al.
    private static void DecodeAc(
        ref QmDecoder decoder,
        byte[] stats,
        int kx,
        int ss,
        int se,
        int al,
        Span<short> block,
        ScanContext context,
        JpegDecodeState state
    )
    {
        ReadOnlySpan<byte> naturalOrder = HuffmanScanDecoder.NaturalOrder;
        for (int k = ss; k <= se; k++)
        {
            int st = 3 * (k - 1);
            if (decoder.Decode(ref stats[st]) != 0)
                break;
            while (decoder.Decode(ref stats[st + 1]) == 0)
            {
                st += 3;
                k++;
                if (k > se)
                {
                    Invalid(context, state, decoder.Overrun);
                    return;
                }
            }

            byte fixedBin = FixedEstimate;
            int sign = decoder.Decode(ref fixedBin);
            st += 2;
            int m = decoder.Decode(ref stats[st]);
            if (m != 0 && decoder.Decode(ref stats[st]) != 0)
            {
                m <<= 1;
                st = k <= kx ? 189 : 217;
                while (decoder.Decode(ref stats[st]) != 0)
                {
                    if ((m <<= 1) == 0x8000)
                    {
                        Invalid(context, state, decoder.Overrun);
                        return;
                    }
                    st++;
                }
            }

            int v = m;
            st += 14;
            while ((m >>= 1) != 0)
                if (decoder.Decode(ref stats[st]) != 0)
                    v |= m;
            v += 1;
            if (sign != 0)
                v = -v;
            block[naturalOrder[k]] = unchecked((short)((uint)v << al));
        }
    }

    // decode_mcu_AC_refine: a correction bit for each coefficient already nonzero, and new coefficients of +-1 << Al,
    // with no end-of-block decision before the previous stage's last nonzero coefficient.
    private static void AcRefine(
        ref QmDecoder decoder,
        byte[] stats,
        JpegScan scan,
        Span<short> block,
        ScanContext context,
        JpegDecodeState state
    )
    {
        ReadOnlySpan<byte> naturalOrder = HuffmanScanDecoder.NaturalOrder;
        int p1 = 1 << scan.Al;
        int m1 = -1 << scan.Al;

        int kex = scan.Se;
        for (; kex > 0; kex--)
            if (block[naturalOrder[kex]] != 0)
                break;

        for (int k = scan.Ss; k <= scan.Se; k++)
        {
            int st = 3 * (k - 1);
            if (k > kex && decoder.Decode(ref stats[st]) != 0)
                break;
            while (true)
            {
                ref short coefficient = ref block[naturalOrder[k]];
                if (coefficient != 0)
                {
                    if (decoder.Decode(ref stats[st + 2]) != 0)
                        coefficient = unchecked((short)(coefficient + (coefficient < 0 ? m1 : p1)));
                    break;
                }
                if (decoder.Decode(ref stats[st + 1]) != 0)
                {
                    byte fixedBin = FixedEstimate;
                    coefficient = (short)(decoder.Decode(ref fixedBin) != 0 ? m1 : p1);
                    break;
                }
                st += 3;
                k++;
                if (k > scan.Se)
                {
                    Invalid(context, state, decoder.Overrun);
                    return;
                }
            }
        }
    }

    // The JWRN_ARITH_BAD_CODE path: entropy->ct = -1, so nothing more is decoded until the next restart. Past the end of
    // the file the decoder reads the virtual EOI's zero data, so the warning would follow it.
    private static bool Invalid(ScanContext context, JpegDecodeState state, bool inputEnded)
    {
        context.Invalid = true;
        if (inputEnded)
            state.Warnings.InputEnded();
        state.Warnings.Corrupt("Corrupt JPEG data: bad arithmetic code.");
        return false;
    }

    // The per-scan decoder state of arith_entropy_decoder besides the QM registers and the statistics areas.
    private sealed class ScanContext(int count)
    {
        public int[] LastDc { get; } = new int[count];
        public int[] DcContext { get; } = new int[count];
        public bool Invalid { get; set; }
    }
}
