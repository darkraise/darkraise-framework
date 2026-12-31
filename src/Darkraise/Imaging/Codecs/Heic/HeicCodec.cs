using System.Buffers.Binary;
using Darkraise.Imaging.Codecs.Heic.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Heic;

/// <summary>
/// The HEIC codec: decodes HEIF images of HEVC intra pictures (Main, Main 10 and Main Still Picture, 4:2:0 and 4:0:0,
/// 8 to 10 bits) with a decoder ported from the HEVC reference software HM, grids and identity items included, with
/// their alpha and their auxiliary images such as depth maps, and encodes stills with an encoder ported from Kvazaar.
/// </summary>
/// <remarks>
/// Decoding delivers 8-bit images as <see cref="PixelFormat.Rgb8"/>, <see cref="PixelFormat.Rgba8"/>,
/// <see cref="PixelFormat.Gray8"/> or <see cref="PixelFormat.GrayAlpha8"/>, and 10-bit images as their 16-bit formats
/// scaled to the full range, with <see cref="ImageInfo.BitsPerSample"/> 10. RGB stays in the file's own colour space,
/// reported by <see cref="ImageInfo.Cicp"/> (from a <c>colr</c> box, else the HEVC stream's VUI, else matrix BT.601
/// with warning <c>heif.colour-unspecified</c>) and <see cref="ImageInfo.IccProfile"/>; the clean aperture is applied
/// and <c>irot</c>/<c>imir</c> are reported as <see cref="ImageInfo.Orientation"/>, never applied. A HEIC file is one
/// frame; <see cref="DecodeRequest.TargetSize"/> is ignored. Range extensions (4:2:2, 4:4:4, depths above 10 bits),
/// multilayer streams and inter pictures fail with <see cref="UnsupportedFormatException"/> or, for a non-intra slice,
/// <see cref="MalformedFileException"/>. Failures are <see cref="MalformedFileException"/>,
/// <see cref="UnsupportedFormatException"/> and <see cref="ImageLimitExceededException"/>.
/// </remarks>
public sealed class HeicCodec : IImageCodec
{
    internal const string FormatId = "heic";

    // Ruling 18: the properties the codec understands beside the layer's own; an essential one outside both is refused.
    internal static readonly IReadOnlySet<string> UnderstoodProperties = new HashSet<string>(StringComparer.Ordinal) { "hvcC" };

    private const string HevcDepthUrn = "urn:mpeg:hevc:2015:auxid:2";
    private const string MpegDepthUrn = "urn:mpeg:mpegB:cicp:systems:auxiliary:depth";

    private static readonly ImageFormatInfo Info = new(
        FormatId,
        "HEIC",
        ["image/heic", "image/heif"],
        [".heic", ".heif", ".hif"]
    );

    // What EncodeFormats hands out: a caller that casts the list back cannot rewrite the array Encode checks.
    private static readonly IReadOnlyList<PixelFormat> EncodedList = Array.AsReadOnly(HeicStillEncoder.Formats);

    /// <summary>Creates the codec; it holds no state.</summary>
    public HeicCodec() { }

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.Encode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => EncodedList;

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.IccProfile | MetadataSupport.Exif | MetadataSupport.Xmp;

    /// <inheritdoc />
    public int SniffLength => 32;

    /// <summary>
    /// Tells whether <paramref name="header"/> opens with an <c>ftyp</c> box whose major brand, or a compatible brand
    /// within the box and the header, is <c>heic</c>, <c>heix</c>, <c>heim</c> or <c>heis</c>, and whose major brand is
    /// not <c>avif</c> or <c>avis</c>, so a file with both brands reaches the codec its major brand names. <c>mif1</c>
    /// alone is not claimed, nor the sequence brands <c>hevc</c> and <c>hevx</c>.
    /// </summary>
    /// <param name="header">The first bytes of the source, up to <see cref="SniffLength"/>.</param>
    /// <returns>True when the box names a HEIC brand.</returns>
    public bool Sniff(ReadOnlySpan<byte> header)
    {
        if (header.Length < 12 || !header[4..8].SequenceEqual("ftyp"u8))
            return false;
        uint size = BinaryPrimitives.ReadUInt32BigEndian(header);
        if (size < 12)
            return false;
        ReadOnlySpan<byte> major = header[8..12];
        if (major.SequenceEqual("avif"u8) || major.SequenceEqual("avis"u8))
            return false;
        if (IsHeicBrand(major))
            return true;
        int end = (int)Math.Min(size, (uint)header.Length);
        for (int at = 16; at + 4 <= end; at += 4)
        {
            if (IsHeicBrand(header.Slice(at, 4)))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Reads the image's description from the container and the HEVC parameter sets and slice headers, without decoding
    /// samples: what <see cref="Decode"/> returns.
    /// </summary>
    /// <param name="source">The HEIC file.</param>
    /// <param name="limits">The limits to enforce.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The description.</returns>
    /// <exception cref="MalformedFileException">The file is not a valid HEIC file.</exception>
    /// <exception cref="UnsupportedFormatException">The file uses a feature the codec does not decode.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds <paramref name="limits"/>.</exception>
    /// <exception cref="OperationCanceledException">The read was cancelled.</exception>
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        return Open(source, new HeifDecodeBudget(limits), cancellationToken).Composer.Identify(cancellationToken);
    }

    /// <summary>
    /// Decodes the image into <paramref name="sink"/>, cropped to <see cref="DecodeRequest.Region"/>, in the coordinates
    /// of the image after its clean aperture; a region over a grid decodes only the tiles it touches.
    /// </summary>
    /// <param name="source">The HEIC file.</param>
    /// <param name="request">Frame 0, the region and the limits; the target size is ignored.</param>
    /// <param name="sink">Receives the header and rows.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <returns>What <see cref="Identify"/> returns.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The frame is not 0, or the region misses the image.</exception>
    /// <exception cref="MalformedFileException">The file is not a valid HEIC file.</exception>
    /// <exception cref="UnsupportedFormatException">The file uses a feature the codec does not decode.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds the request's limits.</exception>
    /// <exception cref="OperationCanceledException">The decode was cancelled.</exception>
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        request.RefuseRegionWithTargetSize();
        CheckFrame(request);
        return Open(source, new HeifDecodeBudget(request.Limits), cancellationToken)
            .Composer.Compose(request, sink, cancellationToken);
    }

    /// <summary>
    /// Lists the auxiliary images of the primary image: alpha, depth maps and any other <c>auxC</c> image, in the order
    /// of their items, a grid's alpha assembled from per-tile alpha items included.
    /// </summary>
    /// <param name="source">The HEIC file.</param>
    /// <param name="limits">The limits to enforce; the number of auxiliary images is capped by them.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The auxiliary images, empty when there are none.</returns>
    /// <exception cref="MalformedFileException">The file is not a valid HEIC file.</exception>
    /// <exception cref="UnsupportedFormatException">The file uses a feature the codec does not decode.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds <paramref name="limits"/>.</exception>
    /// <exception cref="OperationCanceledException">The read was cancelled.</exception>
    public IReadOnlyList<HeicAuxiliaryImage> GetAuxiliaryImages(
        IByteSource source,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        HeifImageDescription description = Open(source, new HeifDecodeBudget(limits), cancellationToken).Description;
        var images = new HeicAuxiliaryImage[description.Auxiliaries.Count];
        for (int index = 0; index < images.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            HeifAuxiliaryItem item = description.Auxiliaries[index];
            HeifCodedNode coded = FirstCoded(item.Image);
            HeicAuxiliaryKind kind = Kind(item.Urn);
            images[index] = new HeicAuxiliaryImage(
                index,
                item.ItemId,
                item.BelongsTo,
                kind,
                item.Urn,
                item.Size.Width,
                item.Size.Height,
                HevcCodedImageDecoder.LumaDepth(coded.Item, coded.Configuration),
                item.Transforms.CleanAperture,
                item.Transforms.Orientation,
                kind == HeicAuxiliaryKind.Depth ? ReadDepthRepresentation(item.Subtype, cancellationToken) : null
            );
        }

        return images;
    }

    /// <summary>
    /// Decodes auxiliary image <paramref name="index"/> of <see cref="GetAuxiliaryImages"/> into <paramref name="sink"/>
    /// at its own size, cropped by its own clean aperture, with its samples unscaled at their native depth:
    /// <see cref="PixelFormat.Gray8"/> up to 8 bits, else <see cref="PixelFormat.Gray16"/> holding the coded values. So
    /// a <see cref="DepthRepresentation"/> applies to the delivered samples directly; alpha is not rescaled either.
    /// </summary>
    /// <param name="source">The HEIC file.</param>
    /// <param name="index">The auxiliary image's index.</param>
    /// <param name="request">Frame 0 and the limits, which bound this call as they bound a decode; the region and target
    /// size are ignored.</param>
    /// <param name="sink">Receives the header and rows.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <returns>
    /// The delivered image: its size after its clean aperture, its format, its bit depth as
    /// <see cref="ImageInfo.BitsPerSample"/>, its own orientation (reported, not applied), and its sample range as
    /// <see cref="CicpColour.FullRange"/> of an <see cref="ImageInfo.Cicp"/> whose code points are unspecified (2).
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">The frame is not 0, or there is no auxiliary image
    /// <paramref name="index"/>.</exception>
    /// <exception cref="MalformedFileException">The file is not a valid HEIC file.</exception>
    /// <exception cref="UnsupportedFormatException">The file uses a feature the codec does not decode.</exception>
    /// <exception cref="ImageLimitExceededException">The file exceeds the request's limits.</exception>
    /// <exception cref="OperationCanceledException">The decode was cancelled.</exception>
    public ImageInfo DecodeAuxiliary(
        IByteSource source,
        int index,
        DecodeRequest request,
        IPixelSink sink,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        request.RefuseRegionWithTargetSize();
        CheckFrame(request);
        HeicImage image = Open(source, new HeifDecodeBudget(request.Limits), cancellationToken);
        IReadOnlyList<HeifAuxiliaryItem> auxiliaries = image.Description.Auxiliaries;
        if (index < 0 || index >= auxiliaries.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(index),
                index,
                $"The image has {auxiliaries.Count} auxiliary image(s); image {index} does not exist."
            );
        }

        AuxiliaryInfo info = image.Composer.ComposeAuxiliary(auxiliaries[index], sink, cancellationToken);
        return new ImageInfo
        {
            FormatId = FormatId,
            Width = info.DeliveredSize.Width,
            Height = info.DeliveredSize.Height,
            PixelFormat = info.Format,
            BitsPerSample = info.Depth,
            FrameCount = 1,
            Orientation = info.Orientation,
            Cicp = new CicpColour(2, 2, 2, info.FullRange),
        };
    }

    /// <summary>
    /// Encodes one frame as a HEIC still. Gray input is coded 4:0:0; RGB input is converted to BT.601 full-range Y'CbCr and
    /// coded 4:2:0, at 8 or 10 bits a sample (<see cref="HeicEncoderOptions.BitDepth"/>). Alpha is written as an auxiliary
    /// 4:0:0 image at <see cref="HeicEncoderOptions.AlphaQuality"/>, unless it is entirely opaque. The ICC profile, EXIF
    /// (with the frame's orientation) and XMP of <see cref="EncoderOptions.Metadata"/> are written beside the image; the
    /// orientation is stored, not applied, and without a profile the file says sRGB. A picture past the size of HEVC's
    /// highest level (35,651,584 samples or a side of 16,888) is written as a grid of tiles, and an odd side is cut by a
    /// clean aperture.
    /// </summary>
    /// <remarks>
    /// Options that are not <see cref="HeicEncoderOptions"/> encode with its defaults and their metadata. The frame is read
    /// before a second one is asked for, and nothing is written when the encode is refused or cancelled.
    /// </remarks>
    /// <param name="frames">One frame, in one of <see cref="EncodeFormats"/>.</param>
    /// <param name="output">Receives the file.</param>
    /// <param name="options">A <see cref="HeicEncoderOptions"/>, or any other options.</param>
    /// <param name="cancellationToken">Checked before each block of 64x64 samples and each pair of converted rows.</param>
    /// <exception cref="ArgumentException">
    /// There is no frame or more than one, or, before anything is coded: the frame is outside <see cref="EncodeFormats"/>,
    /// a side is longer than the 1,048,576 samples a grid holds, the picture has more samples than the largest array, or the
    /// EXIF block has no TIFF header. Also when the file would pass the largest array or, as a grid, 4 GiB.
    /// </exception>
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
        HeicStillEncoder.Encode(
            frames,
            output,
            options as HeicEncoderOptions ?? new HeicEncoderOptions { Metadata = options.Metadata },
            cancellationToken
        );
    }

    private sealed record HeicImage(HeifImageDescription Description, HeifImageComposer Composer);

    private static HeicImage Open(IByteSource source, HeifDecodeBudget budget, CancellationToken cancellationToken)
    {
        HeifImageDescription description = HeifImageReader.Read(source, budget, UnderstoodProperties, cancellationToken);
        var validated = new HashSet<ReadOnlyMemory<byte>>();
        Validate(description.Primary, validated, cancellationToken);
        if (description.Alpha is { } alpha)
            Validate(alpha.Image, validated, cancellationToken);
        return new HeicImage(description, new HeifImageComposer(FormatId, description, new HevcCodedImageDecoder(), budget));
    }

    // Every coded item of the tree is an hvc1 item whose hvcC is a whole record with an SPS. Grid tiles may share one
    // hvcC property, so each distinct record is read once: thousands of tiles naming one large record cost one read.
    private static void Validate(HeifImageNode node, HashSet<ReadOnlyMemory<byte>> validated, CancellationToken cancellationToken)
    {
        switch (node)
        {
            case HeifCodedNode coded:
                if (coded.Item.Type != "hvc1" || validated.Add(coded.Configuration))
                    HevcCodedImageDecoder.LumaDepth(coded.Item, coded.Configuration);
                break;
            case HeifGridNode grid:
                foreach (HeifImageNode tile in grid.Tiles)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Validate(tile, validated, cancellationToken);
                }
                break;
            case HeifIdentityNode identity:
                Validate(identity.Source, validated, cancellationToken);
                break;
        }
    }

    private static HeifCodedNode FirstCoded(HeifImageNode node) =>
        node switch
        {
            HeifCodedNode coded => coded,
            HeifGridNode grid => FirstCoded(grid.Tiles[0]),
            HeifIdentityNode identity => FirstCoded(identity.Source),
            _ => throw new ArgumentOutOfRangeException(nameof(node), node, "Not a HEIF image node."),
        };

    private static void CheckFrame(DecodeRequest request)
    {
        if (request.Frame != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.Frame,
                $"A HEIC image has one frame; frame {request.Frame} does not exist."
            );
        }
    }

    private static HeicAuxiliaryKind Kind(string urn) =>
        HeifAuxiliaryItem.IsAlphaUrn(urn) ? HeicAuxiliaryKind.Alpha
        : urn is HevcDepthUrn or MpegDepthUrn ? HeicAuxiliaryKind.Depth
        : HeicAuxiliaryKind.Other;

    // The auxC subtype bytes as libheif's decode_hevc_aux_sei_messages reads them: a 32-bit length, then SEI NAL units
    // each led by a 32-bit size. The first depth representation information SEI found is the depth map's.
    internal static DepthRepresentation? ReadDepthRepresentation(byte[] subtype, CancellationToken cancellationToken)
    {
        if (subtype.Length == 0)
            return null;
        if (subtype.Length < 4)
            throw new MalformedFileException($"The auxC subtype bytes take {subtype.Length} bytes, fewer than their length.");
        uint total = BinaryPrimitives.ReadUInt32BigEndian(subtype);
        if (total > subtype.Length - 4u)
        {
            throw new MalformedFileException(
                $"The auxC subtype bytes declare {total} bytes of SEI, with {subtype.Length - 4} after their length."
            );
        }

        int end = 4 + (int)total;
        for (int at = 4; at < end; )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (end - at < 4)
                throw new MalformedFileException("The auxC subtype bytes end inside an SEI NAL unit's size.");
            uint size = BinaryPrimitives.ReadUInt32BigEndian(subtype.AsSpan(at));
            at += 4;
            if (size > (uint)(end - at))
                throw new MalformedFileException("An SEI NAL unit of the auxC subtype bytes runs past their end.");
            HevcNalUnit unit = HevcNalUnit.Parse(subtype.AsSpan(at, (int)size));
            at += (int)size;
            if (unit.Type is not (HevcNalTypes.PrefixSei or HevcNalTypes.SuffixSei))
                continue;
            if (HevcSei.Read(unit, null, null).Depth is { } depth)
            {
                return new DepthRepresentation(
                    depth.RepresentationType,
                    depth.DisparityReferenceViewId,
                    depth.ZNear,
                    depth.ZFar,
                    depth.DMin,
                    depth.DMax,
                    Array.AsReadOnly(depth.NonlinearModel)
                );
            }
        }

        return null;
    }

    private static bool IsHeicBrand(ReadOnlySpan<byte> brand) =>
        brand.SequenceEqual("heic"u8)
        || brand.SequenceEqual("heix"u8)
        || brand.SequenceEqual("heim"u8)
        || brand.SequenceEqual("heis"u8);
}
