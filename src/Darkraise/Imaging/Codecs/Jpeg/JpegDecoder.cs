using System.Globalization;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>
/// Decodes a whole JPEG file held in memory: the headers, the limits, then the scans into the output stage. A
/// single-scan sequential Huffman file decodes one MCU row at a time straight to the sink.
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
        JpegHeaders headers = JpegMarkerReader.ReadHeaders(
            new JpegInput(input),
            request.Limits,
            stopAtFirstSos: true,
            cancellationToken
        );
        JpegFrame frame = headers.Frame;
        PixelFormat native = JpegCodec.NativeFormat(headers);
        long decodedBytes = (long)frame.Width * frame.Height * native.BytesPerPixel(0);
        if (decodedBytes > request.Limits.MaxDecompressedBytes)
            throw new ImageLimitExceededException(
                $"The JPEG decodes to {decodedBytes} bytes; the limit is {request.Limits.MaxDecompressedBytes}."
            );
        RefuseUnsupported(headers);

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

        var stage = new JpegOutputStage(frame, JpegColorSpaceRules.Resolve(headers), JpegScalePlan.Full(frame), sink);
        JpegCoefficientStore store = null!;
        store = new JpegCoefficientStore(frame, headers.QuantTables, row => stage.EmitMcuRow(store, row, cancellationToken));
        var state = new JpegDecodeState(input, headers, store);
        HuffmanScanDecoder.DecodeScan(headers.FirstScan, state, cancellationToken);
        store.Finish();

        return JpegCodec.Describe(headers) with
        {
            Warnings = [.. state.Warnings.All],
        };
    }

    // The modes later decoders read: a frame the single-scan Huffman path cannot decode is refused by its SOF marker.
    private static void RefuseUnsupported(JpegHeaders headers)
    {
        JpegFrame frame = headers.Frame;
        string sof = $"SOF{frame.Marker & 15}";
        string? reason =
            frame.Lossless ? "lossless decoding"
            : frame.Arithmetic ? "arithmetic decoding"
            : frame.Progressive ? "progressive decoding"
            : headers.FirstScan.Components.Length != frame.Components.Length ? "a sequential file of several scans"
            : frame.Precision != 8 ? $"{frame.Precision}-bit decoding"
            : frame.Components.Length == 4 ? "four-component decoding"
            : null;
        if (reason is not null)
            throw new UnsupportedFormatException(
                $"{sof} at offset {frame.Offset.ToString(CultureInfo.InvariantCulture)}: {reason} is not supported yet."
            );
    }
}
