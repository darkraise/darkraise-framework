using System.Globalization;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>
/// Decodes a whole JPEG file held in memory: the headers, the limits, then the scans into the output stage. A
/// single-scan sequential file decodes one MCU row at a time straight to the sink; a progressive or multi-scan
/// sequential one decodes every scan into a whole-image coefficient store, then runs one output pass.
/// </summary>
internal static class JpegDecoder
{
    /// <summary>The most times a progressive decode may visit each block across its scans.</summary>
    public const int MaxBlockVisitsPerBlock = 64;

    /// <summary>Decodes <paramref name="input"/> into <paramref name="sink"/> at the stored size.</summary>
    /// <returns>What <see cref="JpegCodec.Identify"/> returns, plus the decode's warnings.</returns>
    /// <exception cref="MalformedFileException">The file is malformed.</exception>
    /// <exception cref="UnsupportedFormatException">The file uses a mode this decoder does not read.</exception>
    /// <exception cref="ImageLimitExceededException">The image exceeds <see cref="DecodeRequest.Limits"/>.</exception>
    public static ImageInfo Decode(byte[] input, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        DecodeLimits limits = request.Limits;
        var jpegInput = new JpegInput(input);
        JpegHeaders headers = JpegMarkerReader.ReadHeaders(jpegInput, limits, stopAtFirstSos: false, cancellationToken);
        JpegFrame frame = headers.Frame;
        PixelFormat native = JpegCodec.NativeFormat(headers);
        long decodedBytes = (long)frame.Width * frame.Height * native.BytesPerPixel(0);
        if (decodedBytes > limits.MaxDecompressedBytes)
            throw new ImageLimitExceededException(
                $"The JPEG decodes to {decodedBytes} bytes; the limit is {limits.MaxDecompressedBytes}."
            );
        RefuseUnsupported(headers);
        CheckScanCount(1, limits, headers.FirstSosOffset);

        // libjpeg's has_multiple_scans: a progressive frame, or a first scan without every component.
        bool multiScan = frame.Progressive || headers.FirstScan.Components.Length != frame.Components.Length;
        JpegOutputStage stage = null!;
        JpegCoefficientStore store = null!;
        void Emit(int row) => stage.EmitMcuRow(store, row, cancellationToken);
        store = multiScan
            ? JpegCoefficientStore.WholeImage(frame, limits, Emit)
            : new JpegCoefficientStore(frame, headers.QuantTables, Emit);

        if (sink is IFormatChoosingSink chooser)
            chooser.ChooseFormat(native, [native]);
        JpegMetadata metadata = headers.Metadata;
        sink.Begin(
            new ImageHeader(
                new SizeI(frame.Width, frame.Height),
                native,
                metadata.Orientation,
                metadata.IccProfile,
                new RectI(0, 0, frame.Width, frame.Height)
            )
        );

        stage = new JpegOutputStage(frame, JpegColorSpaceRules.Resolve(headers), JpegScalePlan.Full(frame), sink);
        var state = new JpegDecodeState(input, headers, store);
        if (multiScan)
        {
            DecodeScans(jpegInput, headers, store, state, limits, cancellationToken);
            store.LastGoodMcuRow = state.LastGoodMcuRow;
        }
        else if (frame.Arithmetic)
            ArithmeticScanDecoder.DecodeScan(headers.FirstScan, state, cancellationToken);
        else
            HuffmanScanDecoder.DecodeScan(headers.FirstScan, state, cancellationToken);
        store.Finish();

        return JpegCodec.Describe(headers) with
        {
            Warnings = [.. state.Warnings.All],
        };
    }

    // The input passes of a multi-scan decode (jdinput.c, jdcoefct.c consume_data): every scan into the whole-image
    // store, each checked against MaxScans and the block-visit budget at its SOS before any of its data is read. The
    // output pass runs afterwards, in the store's Finish.
    private static void DecodeScans(
        JpegInput input,
        JpegHeaders headers,
        JpegCoefficientStore store,
        JpegDecodeState state,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        JpegFrame frame = headers.Frame;
        long frameBlocks = frame.Components.Sum(c => (long)c.BlocksPerLine * c.BlockRows);
        long budget = MaxBlockVisitsPerBlock * frameBlocks;
        long visits = 0;
        int scans = 0;
        JpegScan? scan = headers.FirstScan;
        long offset = headers.FirstSosOffset;
        while (scan is not null)
        {
            CheckScanCount(++scans, limits, offset);
            visits += scan.Components.Sum(c => (long)c.BlocksPerLine * c.BlockRows);
            if (visits > budget)
                throw new ImageLimitExceededException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"SOS at offset {offset}: the scans make {visits} block visits, over the budget of {MaxBlockVisitsPerBlock} visits for each of the frame's {frameBlocks} blocks."
                    )
                );
            store.BeginScan(scan, headers.QuantTables);
            if (frame.Arithmetic)
                ArithmeticScanDecoder.DecodeScan(scan, state, cancellationToken);
            else if (frame.Progressive)
                HuffmanScanDecoder.DecodeProgressiveScan(scan, state, cancellationToken);
            else
                HuffmanScanDecoder.DecodeScan(scan, state, cancellationToken);
            input.Position = state.Position;
            scan = JpegMarkerReader.ReadNextScan(input, headers, cancellationToken, out offset);
        }
    }

    private static void CheckScanCount(int scans, DecodeLimits limits, long offset)
    {
        if (scans > limits.MaxScans)
            throw new ImageLimitExceededException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"SOS at offset {offset}: the file has more than {limits.MaxScans} scans."
                )
            );
    }

    // The modes later decoders read: a frame the DCT paths cannot decode is refused by its SOF marker.
    private static void RefuseUnsupported(JpegHeaders headers)
    {
        JpegFrame frame = headers.Frame;
        string sof = $"SOF{frame.Marker & 15}";
        string? reason =
            frame.Lossless ? "lossless decoding"
            : frame.Precision != 8 ? $"{frame.Precision}-bit decoding"
            : frame.Components.Length == 4 ? "four-component decoding"
            : null;
        if (reason is not null)
            throw new UnsupportedFormatException(
                $"{sof} at offset {frame.Offset.ToString(CultureInfo.InvariantCulture)}: {reason} is not supported yet."
            );
    }
}
