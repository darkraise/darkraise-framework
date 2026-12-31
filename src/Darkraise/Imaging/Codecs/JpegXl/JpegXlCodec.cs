using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Container;
using Darkraise.Imaging.Codecs.JpegXl.Encoding;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Jpeg;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Jpeg;
using Darkraise.Imaging.Codecs.JpegXl.Render;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.JpegXl;

/// <summary>
/// The JPEG XL codec (ISO/IEC 18181), ported from libjxl 0.11.2: bare codestreams and the box container, its
/// <c>jxlp</c> parts, <c>Exif</c>, <c>xml </c> and <c>brob</c> boxes included.
/// </summary>
/// <remarks>
/// <see cref="Identify"/> and <see cref="ReadInfo"/> read the headers, every frame header and table of contents, and
/// the metadata boxes, never pixel data: frame counts and delays count displayed frames, as libjxl coalesces layers
/// into them, and <see cref="ImageInfo.IccProfile"/> is the embedded profile or, for an enumerated colour encoding, the
/// profile libjxl synthesises. An XYB image whose encoding libjxl does not output to (an ICC profile among them) is
/// delivered in linear sRGB to a float choice and in sRGB to an integer one (gray for a gray image), the header's profile
/// describing the rows. Orientation is reported, never applied. Every frame decodes and frames are coalesced as libjxl
/// does by default: zero-duration frames, cropped and placed frames, every blend mode, the reference slots and patches
/// compose into the displayed frames, which <see cref="Decode"/> and <see cref="DecodeFrames"/> deliver; modular frames
/// without a colour transform or in XYB, and VarDCT frames in XYB, YCbCr or without a colour transform, with Gaborish,
/// the edge-preserving filter, any number of passes, splines, noise and upsampling, spot colours rendered, extra
/// channels through <see cref="DecodeExtraChannels"/> and the preview through <see cref="DecodePreview"/>; a modular
/// YCbCr frame, an XYB image in an encoding the codec cannot output and blending in an XYB image's substitute encoding
/// throw <see cref="UnsupportedFormatException"/>. Alpha is delivered straight or premultiplied as the file signals; an
/// image with a black channel is delivered as inverted CMYK (JPEG XL stores 1 - ink), its alpha through
/// <see cref="DecodeExtraChannels"/>. <see cref="TryReconstructJpeg"/> rebuilds a recompressed JPEG from its
/// <c>jbrd</c> box.
/// Failures are <see cref="MalformedFileException"/>, <see cref="UnsupportedFormatException"/> and
/// <see cref="ImageLimitExceededException"/>. <see cref="Encode"/> writes a picture or an animation, at a visual
/// distance (<see cref="JpegXlEncoderOptions.Distance"/>) or without any loss
/// (<see cref="JpegXlEncoderOptions.Lossless"/>), and <see cref="TryRecompressJpeg"/> stores a JPEG in less space so that
/// <see cref="TryReconstructJpeg"/> gives its bytes back.
/// </remarks>
public sealed class JpegXlCodec : IImageCodec, IPushEncodingCodec
{
    internal const string FormatId = "jxl";

    private static readonly ImageFormatInfo Info = new(FormatId, "JPEG XL", ["image/jxl"], [".jxl"]);

    // What EncodeFormats hands out: a caller that casts the list back cannot rewrite the array Encode checks.
    private static readonly IReadOnlyList<PixelFormat> EncodedList = Array.AsReadOnly(JxlEncodeSession.EncodedFormats);

    /// <summary>Creates the codec; it holds no state.</summary>
    public JpegXlCodec() { }

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities =>
        CodecCapabilities.Decode
        | CodecCapabilities.MultiFrameDecode
        | CodecCapabilities.Encode
        | CodecCapabilities.MultiFrameEncode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => EncodedList;

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.IccProfile | MetadataSupport.Exif | MetadataSupport.Xmp;

    /// <inheritdoc />
    public int SniffLength => 12;

    /// <summary>Tells whether <paramref name="header"/> starts a bare codestream (FF 0A) or the container's signature box.</summary>
    /// <param name="header">The first bytes of the source, up to <see cref="SniffLength"/>.</param>
    /// <returns>True for a JPEG XL file.</returns>
    public bool Sniff(ReadOnlySpan<byte> header) => JxlBoxes.IsBareCodestream(header) || header.StartsWith(JxlBoxes.Signature);

    /// <summary>Reads the image's description without decoding its pixels.</summary>
    /// <param name="source">The JPEG XL file.</param>
    /// <param name="limits">The limits to enforce.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The description.</returns>
    /// <exception cref="MalformedFileException">The file is not a valid JPEG XL file.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds <paramref name="limits"/>.</exception>
    /// <exception cref="OperationCanceledException">The read was cancelled.</exception>
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
        Read(source, limits, cancellationToken).ToImageInfo();

    /// <summary>Reads what the file states beyond <see cref="Identify"/>: its colour encoding, bit depth, tone mapping,
    /// extra channels, preview and whether the original JPEG can be rebuilt.</summary>
    /// <param name="source">The JPEG XL file.</param>
    /// <param name="limits">The limits to enforce.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The description.</returns>
    /// <exception cref="MalformedFileException">The file is not a valid JPEG XL file.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds <paramref name="limits"/>.</exception>
    /// <exception cref="OperationCanceledException">The read was cancelled.</exception>
    public JpegXlInfo ReadInfo(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
        Read(source, limits, cancellationToken).ToJpegXlInfo();

    /// <summary>Decodes one displayed frame into <paramref name="sink"/>, in the format it chooses among the
    /// interleaved 8-bit, 16-bit, half and float forms of the image's colour model and alpha (for CMYK, the inverted
    /// 8-bit, 16-bit and float forms).</summary>
    /// <param name="source">The JPEG XL file.</param>
    /// <param name="request">The frame, region and limits.</param>
    /// <param name="sink">Receives the header and rows.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <returns>The image's description.</returns>
    /// <exception cref="MalformedFileException">The file is not a valid JPEG XL file.</exception>
    /// <exception cref="UnsupportedFormatException">The file uses a part of the format not decoded yet.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds the request's limits.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The frame does not exist or the region misses the image.</exception>
    /// <exception cref="OperationCanceledException">The decode was cancelled.</exception>
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        request.RefuseRegionWithTargetSize();
        var file = Read(source, request.Limits, cancellationToken);
        var info = file.ToImageInfo();
        CheckFrame(request, info);
        DecodeStill(file, info, request, sink, cancellationToken);
        return info;
    }

    /// <summary>Decodes the extra channels of one displayed frame, alpha and black included, each as a
    /// <see cref="SampleType.Float32"/> gray buffer at the image's full resolution, cut to the request's region.</summary>
    /// <param name="source">The JPEG XL file.</param>
    /// <param name="request">The frame, region and limits.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <returns>The channels in the file's order, empty when it has none; the caller disposes each.</returns>
    /// <exception cref="MalformedFileException">The file is not a valid JPEG XL file.</exception>
    /// <exception cref="UnsupportedFormatException">The file uses a part of the format not decoded yet.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds the request's limits.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The frame does not exist or the region misses the image.</exception>
    /// <exception cref="OperationCanceledException">The decode was cancelled.</exception>
    public IReadOnlyList<JpegXlExtraChannel> DecodeExtraChannels(
        IByteSource source,
        DecodeRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        request.RefuseRegionWithTargetSize();
        var file = Read(source, request.Limits, cancellationToken);
        var info = file.ToImageInfo();
        CheckFrame(request, info);
        var channels = file.ToJpegXlInfo().ExtraChannels;
        if (channels.Count == 0)
        {
            return [];
        }

        var (decoded, extent) = DecodeFrame(file, info, request, cancellationToken);
        var format = new PixelFormat(ColorModel.Gray, SampleType.Float32);
        var result = new List<JpegXlExtraChannel>(channels.Count);
        try
        {
            for (int ec = 0; ec < channels.Count; ec++)
            {
                var pixels = PixelBuffer.Allocate(extent.Width, extent.Height, format);
                result.Add(new JpegXlExtraChannel(channels[ec], pixels));
                pixels.Orientation = info.Orientation;
                float[] plane = decoded.Extra[ec];
                for (int y = 0; y < extent.Height; y++)
                {
                    JxlCheckpoints.Check(JxlCheckpoint.ExtraChannelRow, y, cancellationToken);
                    plane
                        .AsSpan(((extent.Y + y) * decoded.Width) + extent.X, extent.Width)
                        .CopyTo(MemoryMarshal.Cast<byte, float>(pixels.GetRow(0, y)));
                }
            }
        }
        catch
        {
            foreach (var channel in result)
            {
                channel.Dispose();
            }

            throw;
        }

        return result;
    }

    /// <summary>Decodes the displayed frames in order, each into the sink <paramref name="sink"/> gives for it.</summary>
    /// <param name="source">The JPEG XL file.</param>
    /// <param name="request">The region and limits.</param>
    /// <param name="sink">Receives the frames.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <returns>The image's description.</returns>
    /// <exception cref="MalformedFileException">The file is not a valid JPEG XL file.</exception>
    /// <exception cref="UnsupportedFormatException">The file uses a part of the format not decoded yet.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds the request's limits.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The region misses the image.</exception>
    /// <exception cref="OperationCanceledException">The decode was cancelled.</exception>
    public ImageInfo DecodeFrames(IByteSource source, DecodeRequest request, IFrameSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        request.RefuseRegionWithTargetSize();
        var file = Read(source, request.Limits, cancellationToken);
        var info = file.ToImageInfo();
        CheckFrame(request, info);
        var extent = Extent(request, info);
        DecodeDisplayed(
            file,
            request.Limits,
            (index, decoded) =>
            {
                // The frames before the first asked for are decoded, since later ones blend over them, and not shown.
                if (index < request.Frame)
                {
                    return true;
                }

                var delay = info.Animation is { } animation ? animation.FrameDelays[index] : TimeSpan.Zero;
                if (sink.BeginFrame(index, delay) is not { } pixels)
                {
                    return false;
                }

                Write(file, info, decoded, extent, pixels, cancellationToken);
                return true;
            },
            cancellationToken
        );
        return info;
    }

    /// <summary>Decodes the preview frame the file holds for quick display, in the formats
    /// <see cref="Decode"/> offers, at the preview's size.</summary>
    /// <param name="source">The JPEG XL file.</param>
    /// <param name="sink">Receives the header and rows.</param>
    /// <param name="limits">The limits to enforce.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <returns>False, writing nothing to <paramref name="sink"/>, when the file has no preview.</returns>
    /// <exception cref="MalformedFileException">The file is not a valid JPEG XL file.</exception>
    /// <exception cref="UnsupportedFormatException">The file uses a part of the format not decoded yet.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds <paramref name="limits"/>.</exception>
    /// <exception cref="OperationCanceledException">The decode was cancelled.</exception>
    public bool DecodePreview(IByteSource source, IPixelSink sink, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var file = Read(source, limits, cancellationToken);
        if (file.Scan.Preview is not { } preview)
        {
            return false;
        }

        var codec = file.Header.Codec;
        JxlFrameDecoder.RefuseWhatIsNotBuilt(preview.Header, codec.Image);
        var budget = new JxlDecodeBudget(limits);
        var decoded =
            JxlFrameDecoder.Decode(file.Codestream, preview, codec, budget, new JxlDecoderState(), cancellationToken)
            ?? throw new MalformedFileException("The JPEG XL preview frame is not shown.");
        Write(file, file.ToImageInfo(), decoded, new RectI(0, 0, decoded.Width, decoded.Height), sink, cancellationToken);
        return true;
    }

    /// <summary>Rebuilds the original JPEG of a recompressed file byte for byte from its <c>jbrd</c> box, its single
    /// frame's quantised coefficients, its ICC profile and its Exif and <c>xml </c> boxes.</summary>
    /// <param name="source">The JPEG XL file.</param>
    /// <param name="output">Receives the JPEG; nothing is written unless the whole file was rebuilt.</param>
    /// <param name="limits">The limits to enforce; the coefficients, the box's inflated segments and the rebuilt file
    /// count against <see cref="DecodeLimits.MaxDecompressedBytes"/>.</param>
    /// <param name="cancellationToken">Cancels the rebuild.</param>
    /// <returns>False, writing nothing, when the file has no <c>jbrd</c> box.</returns>
    /// <exception cref="MalformedFileException">The file is not a valid JPEG XL file, or its <c>jbrd</c> box is
    /// damaged or disagrees with the codestream.</exception>
    /// <exception cref="UnsupportedFormatException">The file uses a part of the format not decoded yet.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds <paramref name="limits"/>.</exception>
    /// <exception cref="OperationCanceledException">The rebuild was cancelled.</exception>
    public bool TryReconstructJpeg(IByteSource source, Stream output, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        var file = Read(source, limits, cancellationToken);
        if (!file.HasJpegReconstruction)
        {
            return false;
        }

        var budget = new JxlDecodeBudget(limits);
        var box = file.Codestream.Boxes.First(candidate => candidate.Type == JxlBoxes.Jbrd);
        budget.Charge(box.PayloadSize, "jbrd box");
        byte[] payload = new byte[box.PayloadSize];
        if (source.ReadAt(box.PayloadOffset, payload) != payload.Length)
        {
            throw new MalformedFileException($"The JPEG XL jbrd box at {box.Offset} ends early.");
        }

        var jpeg = JxlJpegDataReader.Decode(payload, budget, cancellationToken);
        int? exifSize = JxlJpegMetadata.ExifBoxSize(jpeg);
        int? xmpSize = JxlJpegMetadata.XmpBoxSize(jpeg);

        // The frame libjxl rebuilds is the first one decoded; a preview or any further frame is refused, as libjxl
        // decodes no frame after it and would take a preview's coefficients.
        if (file.Scan.Preview is not null || file.Scan.Frames.Count != 1)
        {
            throw new MalformedFileException("A JPEG XL file with a jbrd box holds more than one frame.");
        }

        // SetJPEGDataFromICC takes color_encoding.ICC(): an enumerated encoding's is the profile CreateICC made.
        jpeg.SetFromIcc(file.Header.Icc ?? JxlIccProfiles.Create(file.Header.Codec.Image.ColorEncoding) ?? []);
        JxlFrameDecoder.Decode(
            file.Codestream,
            file.Scan.Frames[0],
            file.Header.Codec,
            budget,
            new JxlDecoderState(),
            cancellationToken,
            jpeg
        );
        if (exifSize is not null)
        {
            JxlJpegMetadata.SetExif(
                jpeg,
                MetadataBox(source, file.Codestream.Boxes, JxlBoxes.Exif, limits)
                    ?? throw new MalformedFileException("The JPEG XL jbrd box has an Exif segment, the file no Exif box.")
            );
        }

        if (xmpSize is not null)
        {
            JxlJpegMetadata.SetXmp(
                jpeg,
                MetadataBox(source, file.Codestream.Boxes, JxlBoxes.Xml, limits)
                    ?? throw new MalformedFileException("The JPEG XL jbrd box has an XMP segment, the file no xml box.")
            );
        }

        var (bytes, length) = JxlJpegWriter.Write(jpeg, budget, cancellationToken);
        output.Write(bytes, 0, length);
        return true;
    }

    /// <summary>Encodes one frame as a still, or several as an animation of whole frames.</summary>
    /// <param name="frames">The frames, all of one size and format, each read as it is encoded. An animation shows each for
    /// its delay in whole milliseconds, at least one: JPEG XL merges a frame of no duration into the next. The
    /// orientation of the first frame's buffer is stored, never applied to the pixels.</param>
    /// <param name="output">Receives the file: a bare codestream, or the box container when the options carry Exif or XMP
    /// or a decoder must know that samples have more than 12 bits. Nothing is written before every frame is encoded.</param>
    /// <param name="options"><see cref="JpegXlEncoderOptions"/>, or plain <see cref="EncoderOptions"/> for the defaults.
    /// Without an ICC profile the picture is sRGB. A lossless file embeds the profile byte for byte; a lossy one states the
    /// profile's colour space (its primaries, white point and transfer function) where JPEG XL can, so that every decoder
    /// gives the picture back in it, and embeds the profile otherwise. An Exif block takes the stored orientation.</param>
    /// <param name="cancellationToken">Cancels the encode.</param>
    /// <exception cref="ArgumentException">There is no frame, a frame differs from the first in size or format, its format is
    /// not in <see cref="EncodeFormats"/>, it has more than 262,144 pixels on a side or 268,435,456 in all, or the ICC
    /// profile is not one for its colours. A lossy encode also refuses a profile other than a gray one with a curve or an RGB
    /// one with a matrix and curves, and one of these with a lookup table beside them or of PQ or HLG: convert the picture
    /// first, or encode it losslessly.</exception>
    /// <exception cref="OperationCanceledException">The encode was cancelled.</exception>
    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        using var session = new JxlEncodeSession(output, options, nameof(frames), cancellationToken);
        foreach (EncodeFrame frame in frames)
        {
            session.Add(frame);
        }

        session.Finish();
    }

    /// <summary>Stores a JPEG as a JPEG XL file, smaller for all but the smallest JPEGs, from which
    /// <see cref="TryReconstructJpeg"/> rebuilds it byte for byte and which every JPEG XL decoder shows.</summary>
    /// <remarks>The JPEG's own coefficients are kept, not its decoded pixels, and its ICC profile, Exif and XMP become the
    /// file's. Before anything is written the JPEG is rebuilt from what was read of it and compared. The finished file is not
    /// read back: a caller that deletes its JPEG checks it first with <see cref="TryReconstructJpeg"/>. An ICC profile for
    /// other colours than the picture's comes back with the JPEG but does not describe the JPEG XL picture. Another version
    /// of .NET may write another file for the same JPEG, because what rebuilds the JPEG is compressed with .NET's Brotli
    /// encoder; the JPEG that comes back is the same.</remarks>
    /// <param name="source">The JPEG, baseline or progressive.</param>
    /// <param name="output">Receives the JPEG XL file; nothing is written on false or on an exception.</param>
    /// <param name="options">Only <see cref="JpegXlEncoderOptions.Effort"/> is used; null for the defaults.</param>
    /// <param name="limits">The limits to enforce on the JPEG. <see cref="DecodeLimits.MaxDecompressedBytes"/> bounds what
    /// the call holds, about 16 bytes per pixel for a 4:2:0 photograph and up to 45 for a dense 4:4:4 one.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>False when JPEG XL cannot carry the JPEG byte for byte: arithmetic or lossless coding, 12-bit samples, 2 or 4
    /// components, a sampling factor above 2, a damaged ICC profile, or data its decoder would not write back alike.</returns>
    /// <exception cref="MalformedFileException">The file is not a valid JPEG, or <paramref name="source"/> gives fewer bytes
    /// than its length.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds <paramref name="limits"/>, or its scans visit its
    /// blocks more than 64 times each, the limit of <see cref="Codecs.Jpeg.JpegCodec"/> too.</exception>
    /// <exception cref="OperationCanceledException">The work was cancelled.</exception>
    public bool TryRecompressJpeg(
        IByteSource source,
        Stream output,
        JpegXlEncoderOptions? options,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(limits);
        byte[] file = ReadJpeg(source, limits, cancellationToken);
        return JxlJpegRecompressor.TryRead(file, limits, out JxlJpegData? jpeg, out _, cancellationToken)
            && jpeg is not null
            && TryStore(jpeg, file, output, options, limits, cancellationToken);
    }

    // Writes what was read of file; false, and nothing written, when it does not give the file back.
    internal static bool TryStore(
        JxlJpegData jpeg,
        ReadOnlySpan<byte> file,
        Stream output,
        JpegXlEncoderOptions? options,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        if (!ComesBack(jpeg, file, limits, cancellationToken))
        {
            return false;
        }

        JxlJpegFacts facts = JxlJpegRecompressor.Describe(jpeg);
        byte[] reconstruction = JxlJpegRecompressor.WriteReconstructionData(jpeg, cancellationToken);

        // A gray JPEG may carry an RGB profile, whose colour space the file then states.
        bool gray = facts.IccProfile is { } icc ? JxlFileWriter.IsProfileOf(icc, gray: true) : jpeg.Components.Length == 1;
        JxlCodecMetadata metadata = JxlFileWriter.Describe(
            jpeg.Width,
            jpeg.Height,
            bitsPerSample: 8,
            JxlFileWriter.ExactColours(gray, facts.IccProfile is not null),
            alpha: false,
            lossy: false,
            facts.Orientation
        );
        if (!JxlFileWriter.TryWriteImageHeader(metadata, facts.IccProfile, out byte[] header, cancellationToken))
        {
            return false;
        }

        var parameters = new JxlEncoderParameters(JxlFrameKind.Jpeg, 0, (options ?? new JpegXlEncoderOptions()).Effort);
        JxlEncodedFrame frame = JxlFrameEncoder.EncodeJpeg(jpeg, facts, metadata, parameters, cancellationToken);
        JxlFileWriter.Write(
            output,
            metadata,
            facts.IccProfile?.Length ?? 0,
            header,
            [frame],
            new JxlFileBoxes(facts.Exif, facts.Xmp, reconstruction),
            cancellationToken
        );
        return true;
    }

    IPushEncodeSession IPushEncodingCodec.BeginPush(Stream output, EncoderOptions options, CancellationToken cancellationToken) =>
        new JxlEncodeSession(output, options, "frame", cancellationToken);

    // The length is checked before the array is allocated, and the token between reads, since a slow source may return
    // little at a time.
    private static byte[] ReadJpeg(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        long length = source.Length;
        long limit = Math.Min(limits.MaxInputBytes, Array.MaxLength);
        if (length > limit)
        {
            throw new ImageLimitExceededException($"The JPEG is {length} bytes; the limit is {limit}.");
        }

        byte[] file = AllocationHook.Allocate<byte>(length);
        int filled = 0;
        while (filled < file.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = source.ReadAt(filled, file.AsSpan(filled));
            if (read <= 0)
            {
                throw new MalformedFileException($"The JPEG ends at {filled}, not at its length {length}.");
            }

            filled += read;
        }

        return file;
    }

    // Whether the decoder's own writer gives the file back from what was read of it.
    private static bool ComesBack(
        JxlJpegData jpeg,
        ReadOnlySpan<byte> file,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var (bytes, length) = JxlJpegWriter.Write(jpeg, new JxlDecodeBudget(limits), cancellationToken);
            return bytes.AsSpan(0, length).SequenceEqual(file);
        }
        catch (MalformedFileException)
        {
            return false;
        }
    }

    private static void CheckFrame(DecodeRequest request, ImageInfo info)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(request.Frame, nameof(request));
        if (request.Frame >= info.FrameCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.Frame,
                $"The JPEG XL image has {info.FrameCount} frame(s); frame {request.Frame} does not exist."
            );
        }
    }

    // One displayed frame, delivered whole or cut to the request's region.
    private static void DecodeStill(
        JxlFile file,
        ImageInfo info,
        DecodeRequest request,
        IPixelSink sink,
        CancellationToken cancellationToken
    )
    {
        var (decoded, extent) = DecodeFrame(file, info, request, cancellationToken);
        Write(file, info, decoded, extent, sink, cancellationToken);
    }

    private static void Write(
        JxlFile file,
        ImageInfo info,
        JxlDecodedFrame decoded,
        RectI extent,
        IPixelSink sink,
        CancellationToken cancellationToken
    ) =>
        JxlImageOutput.Write(
            decoded,
            file.Header.Codec.Image,
            info.Orientation,
            info.IccProfile,
            extent,
            sink,
            cancellationToken
        );

    // The displayed frame the request names, with the extent of it the request asks for.
    private static (JxlDecodedFrame Frame, RectI Extent) DecodeFrame(
        JxlFile file,
        ImageInfo info,
        DecodeRequest request,
        CancellationToken cancellationToken
    )
    {
        var extent = Extent(request, info);
        JxlDecodedFrame? shown = null;
        DecodeDisplayed(
            file,
            request.Limits,
            (index, decoded) =>
            {
                shown = index == request.Frame ? decoded : null;
                return shown is null;
            },
            cancellationToken,
            request.Frame
        );
        return (shown ?? throw new MalformedFileException("A JPEG XL codestream ends before the frame it shows."), extent);
    }

    private static RectI Extent(DecodeRequest request, ImageInfo info)
    {
        var canvas = new RectI(0, 0, info.Width, info.Height);
        RectI extent = request.Region is { } region ? RectI.Intersect(region, canvas) : canvas;
        if (extent.IsEmpty)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                $"The region {request.Region} misses the {info.Width}x{info.Height} image."
            );
        }

        return extent;
    }

    // The frames in order, as libjxl coalesces them: every frame is decoded, blended and saved, and each displayed one
    // goes to show with its index until show returns false. The preview frame is skipped, its header counted as
    // InitFrame counts it. With wanted, the one displayed frame a caller needs, every frame up to it is charged before
    // the first is decoded, so a file that asks for too much is refused at once.
    private static void DecodeDisplayed(
        JxlFile file,
        DecodeLimits limits,
        Func<int, JxlDecodedFrame, bool> show,
        CancellationToken cancellationToken,
        int? wanted = null
    )
    {
        var codec = file.Header.Codec;
        foreach (var frame in file.Scan.Frames)
        {
            JxlFrameDecoder.RefuseWhatIsNotBuilt(frame.Header, codec.Image);
        }

        var budget = new JxlDecodeBudget(limits);
        var state = new JxlDecoderState();
        if (file.Scan.Preview is { } preview)
        {
            state.Index = state.Index.Next(preview.Header);
        }

        if (wanted is { } last)
        {
            foreach (var frame in file.Scan.Frames)
            {
                budget.ChargeFrame(JxlFrameDecoder.DecodedBytes(frame, codec));
                if (frame.IsDisplayed && last-- == 0)
                {
                    break;
                }
            }
        }

        int index = 0;
        foreach (var frame in file.Scan.Frames)
        {
            JxlCheckpoints.Check(JxlCheckpoint.Frame, index, cancellationToken);
            if (
                JxlFrameDecoder.Decode(
                    file.Codestream,
                    frame,
                    codec,
                    budget,
                    state,
                    cancellationToken,
                    charged: wanted is not null
                )
                is not { } decoded
            )
            {
                continue;
            }

            bool more = !frame.IsDisplayed || show(index++, decoded);
            foreach (float[] plane in decoded.Color.Concat(decoded.Extra))
            {
                budget.Release(plane);
            }

            if (!more)
            {
                return;
            }
        }
    }

    private static JxlFile Read(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        var readLimits = new JxlReadLimits(limits.MaxMetadataBytes, limits.MaxItems);
        var codestream = JxlCodestream.Open(source, readLimits, cancellationToken);
        var header = JxlHeader.Read(codestream.Length, codestream.Fetch, readLimits, cancellationToken);
        var codec = header.Codec;
        JxlFrameScan.CheckSize(limits, codec.Width, codec.Height);
        if (codec.Image.PreviewSize is { } preview)
        {
            JxlFrameScan.CheckSize(limits, preview.Width, preview.Height);
        }

        var scan = JxlFrameScan.Read(codestream, header, limits, cancellationToken);
        byte[]? exif = null,
            xmp = null;
        long kept = header.Icc?.Length ?? 0;
        bool jbrd = false;
        foreach (var box in codestream.Boxes)
        {
            JxlCheckpoints.Check(JxlCheckpoint.MetadataBox, box.Offset, cancellationToken);
            switch (box.Type)
            {
                case JxlBoxes.Exif when exif is null:
                    Keep(box, box.PayloadSize, limits, ref kept);
                    exif = ExifBlock(Payload(source, box.PayloadOffset, box.PayloadSize, limits), box.Offset);
                    break;
                case JxlBoxes.Xml when xmp is null && box.PayloadSize > 0:
                    Keep(box, box.PayloadSize, limits, ref kept);
                    xmp = Payload(source, box.PayloadOffset, box.PayloadSize, limits);
                    break;
                case JxlBoxes.Brob when box.PayloadSize >= 4:
                    uint inner = BinaryPrimitives.ReadUInt32BigEndian(Payload(source, box.PayloadOffset, 4, limits));
                    if (inner == JxlBoxes.Exif && exif is null)
                    {
                        byte[] payload = Inflate(source, box, limits, limits.MaxMetadataBytes - kept);
                        Keep(box, payload.Length, limits, ref kept);
                        exif = ExifBlock(payload, box.Offset);
                    }
                    else if (inner == JxlBoxes.Xml && xmp is null)
                    {
                        byte[] packet = Inflate(source, box, limits, limits.MaxMetadataBytes - kept);
                        Keep(box, packet.Length, limits, ref kept);
                        xmp = packet.Length > 0 ? packet : null;
                    }

                    break;
                case JxlBoxes.Jbrd:
                    jbrd = true;
                    break;
            }
        }

        return new JxlFile(codestream, header, scan, exif, xmp, jbrd);
    }

    // The ICC profile, EXIF and XMP a decode keeps are charged together against MaxMetadataBytes, each before it is
    // allocated (an inflated block as it grows), as the other codecs charge them.
    private static void Keep(JxlBox box, long length, DecodeLimits limits, ref long kept)
    {
        if (length > limits.MaxMetadataBytes - kept)
        {
            throw new ImageLimitExceededException(
                $"The JPEG XL box at {box.Offset} brings the file's metadata to {kept + length} bytes, over the MaxMetadataBytes limit of {limits.MaxMetadataBytes}."
            );
        }

        kept += length;
    }

    private static byte[] Payload(IByteSource source, long offset, long length, DecodeLimits limits)
    {
        if (length > limits.MaxMetadataBytes)
        {
            throw new ImageLimitExceededException(
                $"A JPEG XL metadata box at {offset} holds {length} bytes, over the MaxMetadataBytes limit of {limits.MaxMetadataBytes}."
            );
        }

        byte[] bytes = new byte[length];
        if (source.ReadAt(offset, bytes) != length)
        {
            throw new MalformedFileException($"The JPEG XL box payload at {offset} ends early.");
        }

        return bytes;
    }

    // The whole payload of the first box of the type, inflated when it is a brob box; null when there is none. Read
    // charged the block already: this copy only feeds the rebuilt segment.
    private static byte[]? MetadataBox(IByteSource source, IReadOnlyList<JxlBox> boxes, uint type, DecodeLimits limits)
    {
        foreach (var box in boxes)
        {
            if (box.Type == type)
            {
                return Payload(source, box.PayloadOffset, box.PayloadSize, limits);
            }

            if (
                box.Type == JxlBoxes.Brob
                && box.PayloadSize >= 4
                && BinaryPrimitives.ReadUInt32BigEndian(Payload(source, box.PayloadOffset, 4, limits)) == type
            )
            {
                return Inflate(source, box, limits, limits.MaxMetadataBytes);
            }
        }

        return null;
    }

    // An Exif box holds the offset of the TIFF header after a 4-byte field, then the block.
    private static byte[] ExifBlock(byte[] payload, long offset)
    {
        if (payload.Length < 4)
        {
            throw new MalformedFileException($"The JPEG XL Exif box at {offset} has no TIFF header offset.");
        }

        uint skip = BinaryPrimitives.ReadUInt32BigEndian(payload);
        if (skip > payload.Length - 4)
        {
            throw new MalformedFileException($"The JPEG XL Exif box at {offset} puts its TIFF header past its end.");
        }

        return payload[(int)(4 + skip)..];
    }

    // A brob box's payload after its inner type, Brotli-compressed, inflated no further than room bytes.
    private static byte[] Inflate(IByteSource source, JxlBox box, DecodeLimits limits, long room)
    {
        byte[] compressed = Payload(source, box.PayloadOffset + 4, box.PayloadSize - 4, limits);
        try
        {
            using var input = new MemoryStream(compressed, writable: false);
            using var brotli = new BrotliStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            byte[] buffer = new byte[16_384];
            int read;
            while ((read = brotli.Read(buffer)) > 0)
            {
                if (output.Length + read > room)
                {
                    throw new ImageLimitExceededException(
                        $"The JPEG XL brob box at {box.Offset} inflates past the {room} bytes left under the MaxMetadataBytes limit of {limits.MaxMetadataBytes}."
                    );
                }

                output.Write(buffer, 0, read);
            }

            return output.ToArray();
        }
        // BrotliStream reports invalid data with InvalidOperationException and a truncated stream with InvalidDataException.
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException)
        {
            throw new MalformedFileException($"The JPEG XL brob box at {box.Offset} is not a valid Brotli stream.", e);
        }
    }

    private sealed record JxlFile(
        JxlCodestream Codestream,
        JxlHeaderInfo Header,
        JxlFrameScan Scan,
        byte[]? Exif,
        byte[]? Xmp,
        bool HasJpegReconstruction
    )
    {
        private JxlImageMetadata Image => Header.Codec.Image;

        public ImageInfo ToImageInfo()
        {
            var displayed = Scan.Displayed.ToList();
            AnimationInfo? animation = null;
            if (Image.Animation is { } header)
            {
                animation = new AnimationInfo
                {
                    LoopCount = (int)Math.Min(header.NumLoops, int.MaxValue),
                    FrameDelays = [.. displayed.Select(frame => Delay(frame.Header.Duration, header))],
                };
            }

            return new ImageInfo
            {
                FormatId = FormatId,
                Width = (int)Header.Codec.Width,
                Height = (int)Header.Codec.Height,
                PixelFormat = JxlImageOutput.NativeFormat(Image),
                BitsPerSample = (int)Image.BitDepth.BitsPerSample,
                FrameCount = displayed.Count,
                Animation = animation,
                Orientation = Image.Orientation,
                IccProfile = Header.Icc ?? JxlIccProfiles.Create(Image.ColorEncoding),
                Exif = Exif,
                Xmp = Xmp,
            };
        }

        public JpegXlInfo ToJpegXlInfo() =>
            new()
            {
                Width = (int)Header.Codec.Width,
                Height = (int)Header.Codec.Height,
                Orientation = Image.Orientation,
                ColorEncoding = Public(Image.ColorEncoding),
                XybEncoded = Image.XybEncoded,
                BitsPerSample = (int)Image.BitDepth.BitsPerSample,
                ExponentBitsPerSample = (int)Image.BitDepth.ExponentBitsPerSample,
                IntensityTarget = Image.ToneMapping.IntensityTarget,
                MinNits = Image.ToneMapping.MinNits,
                RelativeToMaxDisplay = Image.ToneMapping.RelativeToMaxDisplay,
                LinearBelow = Image.ToneMapping.LinearBelow,
                ExtraChannels = [.. Image.ExtraChannels.Select(Public)],
                PreviewSize = Image.PreviewSize is { } preview ? new SizeI((int)preview.Width, (int)preview.Height) : null,
                HasJpegReconstruction = HasJpegReconstruction,
                FrameNames = [.. Scan.Displayed.Select(frame => frame.Header.Name)],
            };

        // The header can state a delay of thousands of years more than a TimeSpan holds; the longest one stands for it.
        private static TimeSpan Delay(uint duration, JxlAnimationHeader header) =>
            TimeSpan.FromTicks(
                long.CreateSaturating(
                    (Int128)duration * header.TpsDenominator * TimeSpan.TicksPerSecond / Math.Max(header.TpsNumerator, 1u)
                )
            );

        private static JpegXlColorEncoding Public(JxlColorEncoding encoding)
        {
            var white = encoding.WhitePointXy;
            var (red, green, blue) = encoding.PrimariesXy;
            return new JpegXlColorEncoding
            {
                HasIccProfile = encoding.WantIcc,
                ColorSpace = (JpegXlColorSpace)encoding.ColorSpace,
                WhitePoint = (JpegXlWhitePoint)encoding.WhitePoint,
                WhitePointXy = new PointD(white.X, white.Y),
                Primaries = (JpegXlPrimaries)encoding.Primaries,
                Red = new PointD(red.X, red.Y),
                Green = new PointD(green.X, green.Y),
                Blue = new PointD(blue.X, blue.Y),
                TransferFunction = (JpegXlTransferFunction)encoding.Transfer,
                Gamma = encoding.Transfer == JxlTransfer.Gamma ? encoding.GammaValue : 0,
                RenderingIntent = (JpegXlRenderingIntent)encoding.RenderingIntent,
            };
        }

        private static JpegXlExtraChannelInfo Public(JxlExtraChannelInfo channel) =>
            new()
            {
                Type = (JpegXlExtraChannelType)channel.Type,
                Name = channel.Name,
                BitsPerSample = (int)channel.BitDepth.BitsPerSample,
                ExponentBitsPerSample = (int)channel.BitDepth.ExponentBitsPerSample,
                DimensionShift = channel.DimShift,
                AlphaPremultiplied = channel.Type == JxlExtraChannelType.Alpha && channel.AlphaAssociated,
                SpotColor = channel.Type == JxlExtraChannelType.SpotColor ? channel.SpotColor : [],
                CfaChannel = channel.Type == JxlExtraChannelType.Cfa ? (int)channel.CfaChannel : 0,
            };
    }
}
