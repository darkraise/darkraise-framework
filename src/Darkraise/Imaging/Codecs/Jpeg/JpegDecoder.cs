using System.Globalization;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>
/// Decodes a whole JPEG file held in memory: the headers, the limits, then the scans into the output stage. A
/// single-scan sequential file decodes one MCU row at a time straight to the sink; a progressive or multi-scan
/// sequential one decodes every scan into a whole-image coefficient store, then runs one output pass. A DCT file decodes
/// at the 1/d scale <see cref="DecodeRequest.TargetSize"/> chooses; a lossless file decodes every scan into a
/// whole-image sample store, then runs one output pass, and is never scaled.
/// </summary>
internal static class JpegDecoder
{
    /// <summary>The most times a progressive decode may visit each block across its scans.</summary>
    public const int MaxBlockVisitsPerBlock = 64;

    // What the colour conversion writes itself.
    private static readonly PixelFormat[] YCbCrFormats = [PixelFormat.Rgb8, PixelFormat.Rgba8, PixelFormat.Bgra8];

    /// <summary>Decodes <paramref name="input"/> into <paramref name="sink"/> at the stored size or the scale its target size chooses.</summary>
    /// <returns>What <see cref="JpegCodec.Identify"/> returns (the stored size), plus the decode's warnings.</returns>
    /// <exception cref="MalformedFileException">The file is malformed.</exception>
    /// <exception cref="UnsupportedFormatException">The file uses a mode this decoder does not read.</exception>
    /// <exception cref="LimitExceededException">The image exceeds <see cref="DecodeRequest.Limits"/>.</exception>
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
            throw new LimitExceededException(
                $"The JPEG decodes to {decodedBytes} bytes; the limit is {limits.MaxDecompressedBytes}."
            );
        RefuseUnsupported(headers);
        CheckScanCount(1, limits, headers.FirstSosOffset);
        if (frame.Lossless)
            return DecodeLossless(input, jpegInput, headers, native, limits, sink, cancellationToken);

        // libjpeg's has_multiple_scans: a progressive frame, or a first scan without every component.
        bool multiScan = frame.Progressive || headers.FirstScan.Components.Length != frame.Components.Length;
        JpegOutputStage stage = null!;
        JpegCoefficientStore store = null!;
        void Emit(int row) => stage.EmitMcuRow(store, row, cancellationToken);
        store = multiScan
            ? JpegCoefficientStore.WholeImage(frame, limits, Emit)
            : new JpegCoefficientStore(frame, headers.QuantTables, Emit);

        JpegScalePlan scale = JpegScalePlan.For(frame, request.TargetSize);
        JpegColorSpace colorSpace = JpegColorSpaceRules.Resolve(headers);
        IReadOnlyList<PixelFormat> formats =
            native == PixelFormat.Rgb8 && colorSpace == JpegColorSpace.YCbCr ? YCbCrFormats : [native];
        BufferSink? direct = ConvertingSink.Direct(sink, native, formats, out PixelFormat format);
        if (direct is null)
            format = Choose(sink, native, formats);
        RgbLayout layout =
            format == PixelFormat.Rgba8 ? RgbLayout.Rgba
            : format == PixelFormat.Bgra8 ? RgbLayout.Bgra
            : RgbLayout.Rgb;
        stage = new JpegOutputStage(frame, colorSpace, scale, sink, layout, direct is not null);
        if (direct is null)
            sink.Begin(Header(headers, format, scale));
        else
            stage.Begin(direct.BeginDirect(Header(headers, format, scale)));
        var state = new JpegDecodeState(input, headers, store);
        StartEntropyData(jpegInput, headers, state);
        if (multiScan)
        {
            DecodeScans(jpegInput, headers, store, state, limits, cancellationToken);
            store.LastGoodMcuRow = state.LastGoodMcuRow;
        }
        else
        {
            if (frame.Arithmetic)
                ArithmeticScanDecoder.DecodeScan(headers.FirstScan, state, cancellationToken);
            else
                HuffmanScanDecoder.DecodeScan(headers.FirstScan, state, cancellationToken);
            // jpeg_finish_decompress reads the markers on to the EOI; a file without multiple scans meeting another SOS
            // there is JERR_EOI_EXPECTED.
            jpegInput.Position = state.Position;
            if (JpegMarkerReader.ReadNextScan(jpegInput, headers, state.Warnings, cancellationToken, out long next) is not null)
                throw new MalformedFileException(
                    $"SOS at offset {next.ToString(CultureInfo.InvariantCulture)}: a second scan follows a scan that held every component."
                );
        }
        store.Finish();
        direct?.EndDirect();

        return JpegCodec.Describe(headers) with
        {
            Warnings = [.. state.Warnings.All],
        };
    }

    // jdlossls.c through jddiffct.c's consume_data: every scan into the whole-image sample store, then one output pass.
    private static ImageInfo DecodeLossless(
        byte[] input,
        JpegInput jpegInput,
        JpegHeaders headers,
        PixelFormat native,
        DecodeLimits limits,
        IPixelSink sink,
        CancellationToken cancellationToken
    )
    {
        JpegFrame frame = headers.Frame;
        JpegSampleStore samples = JpegSampleStore.Create(frame, limits);
        JpegScalePlan scale = JpegScalePlan.Full(frame);
        var stage = new JpegOutputStage(frame, JpegColorSpaceRules.Resolve(headers), scale, sink);
        sink.Begin(Header(headers, Choose(sink, native, [native]), scale));
        var state = new JpegDecodeState(input, headers, samples);
        StartEntropyData(jpegInput, headers, state);
        DecodeScans(jpegInput, headers, null, state, limits, cancellationToken);
        stage.EmitSamples(samples, cancellationToken);
        return JpegCodec.Describe(headers) with { Warnings = [.. state.Warnings.All] };
    }

    // From the first scan on, the file reads as libjpeg's source manager supplies it past the end, and the bytes the
    // header markers discarded become the decode's first warning.
    private static void StartEntropyData(JpegInput input, JpegHeaders headers, JpegDecodeState state)
    {
        input.PadWithEoi = true;
        if (headers.DiscardedBytes == 0)
            return;
        state.Warnings.Corrupt(
            string.Create(
                CultureInfo.InvariantCulture,
                $"Corrupt JPEG data: {headers.DiscardedBytes} extraneous bytes before a header marker."
            )
        );
        headers.DiscardedBytes = 0;
    }

    // The native format unless the sink takes another one that is offered.
    private static PixelFormat Choose(IPixelSink sink, PixelFormat native, IReadOnlyList<PixelFormat> formats)
    {
        PixelFormat chosen = sink is IFormatChoosingSink chooser ? chooser.ChooseFormat(native, formats) : native;
        return formats.Contains(chosen) ? chosen : native;
    }

    private static ImageHeader Header(JpegHeaders headers, PixelFormat format, JpegScalePlan scale) =>
        new(
            new SizeI(scale.Width, scale.Height),
            format,
            headers.Metadata.Orientation,
            headers.Metadata.IccProfile,
            new RectI(0, 0, scale.Width, scale.Height)
        );

    // The input passes of a multi-scan decode (jdinput.c, jdcoefct.c consume_data): every scan into the whole-image
    // store, each checked against MaxScans and the block-visit budget at its SOS before any of its data is read. The
    // output pass runs afterwards, in the store's Finish. A lossless decode has no coefficient store: its scans write
    // the state's samples.
    private static void DecodeScans(
        JpegInput input,
        JpegHeaders headers,
        JpegCoefficientStore? store,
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
                throw new LimitExceededException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"SOS at offset {offset}: the scans make {visits} block visits, over the budget of {MaxBlockVisitsPerBlock} visits for each of the frame's {frameBlocks} blocks."
                    )
                );
            if (store?.BeginScan(scan, headers.QuantTables) == false)
                state.Warnings.Corrupt("Corrupt JPEG data: inconsistent progression sequence.");
            if (frame.Lossless)
                LosslessScanDecoder.DecodeScan(scan, state, cancellationToken);
            else if (frame.Arithmetic)
                ArithmeticScanDecoder.DecodeScan(scan, state, cancellationToken);
            else if (frame.Progressive)
                HuffmanScanDecoder.DecodeProgressiveScan(scan, state, cancellationToken);
            else
                HuffmanScanDecoder.DecodeScan(scan, state, cancellationToken);
            input.Position = state.Position;
            scan = JpegMarkerReader.ReadNextScan(input, headers, state.Warnings, cancellationToken, out offset);
        }
    }

    private static void CheckScanCount(int scans, DecodeLimits limits, long offset)
    {
        if (scans > limits.MaxScans)
            throw new LimitExceededException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"SOS at offset {offset}: the file has more than {limits.MaxScans} scans."
                )
            );
    }

    // The modes libjpeg-turbo 3.1.4.1 does not read, refused by their SOF marker: arithmetic lossless frames (jdmaster.c,
    // JERR_ARITH_NOTIMPL) and every colour conversion of a lossless frame (jdcolor.c, JERR_CONVERSION_NOTIMPL).
    private static void RefuseUnsupported(JpegHeaders headers)
    {
        JpegFrame frame = headers.Frame;
        if (!frame.Lossless)
            return;
        string at = $"SOF{frame.Marker & 15} at offset {frame.Offset.ToString(CultureInfo.InvariantCulture)}";
        if (frame.Arithmetic)
            throw new UnsupportedFormatException($"{at}: arithmetic lossless decoding is not supported.");
        string? converted = JpegColorSpaceRules.Resolve(headers) switch
        {
            JpegColorSpace.YCbCr => "YCbCr",
            JpegColorSpace.Ycck => "YCCK",
            _ => null,
        };
        if (converted is not null)
            throw new UnsupportedFormatException(
                $"{at}: a lossless frame in {converted} needs a colour conversion, which lossless decoding does not allow."
            );
    }
}
