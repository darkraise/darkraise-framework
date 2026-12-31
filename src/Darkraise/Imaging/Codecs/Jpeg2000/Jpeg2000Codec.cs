using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

/// <summary>
/// The JPEG 2000 codec, a managed port of OpenJPEG 2.5.4: reads and writes JP2 files and bare codestreams (ITU-T T.800),
/// lossless or lossy, and reads high throughput codestreams (JPH, ITU-T T.814).
/// </summary>
/// <remarks>
/// <para>
/// A decode delivers gray, RGB, CMYK or CIELab pixels, gray and RGB with their alpha channel, 8 bits a sample when no
/// delivered component has more than 8 and 16 bits otherwise, scaled to the full range. Palettes are looked up, channel
/// definitions put the colours in order and name the alpha channel, YCbCr is converted to RGB, and coarser components are
/// repeated. A bare codestream names no colour space: its first component is gray and its first three are RGB, or YCbCr
/// where the second is stored more coarsely than the first. An ICC profile is reported, never applied. A CIELab picture is
/// offered to an <see cref="IFormatChoosingSink"/> as sRGB too. The alpha channel of a CMYK or CIELab picture is dropped.
/// </para>
/// <para>
/// A file that is cut or damaged behind its headers is decoded as far as it goes, with zero samples for a tile that is
/// missing, and <see cref="ImageInfo.Warnings"/> says so: <c>jpeg2000.truncated</c>, <c>jpeg2000.damaged</c>,
/// <c>jpeg2000.precision-reduced</c> for code-blocks of over 30 bit-planes, and <c>jpeg2000.profile-ignored</c> for an ICC
/// profile of another colour model than the picture's.
/// </para>
/// </remarks>
public sealed class Jpeg2000Codec : IImageCodec
{
    // The token is checked, and the sink written, once a band of delivered rows.
    private const int BandRows = 256;
    private const int BandBytes = 1 << 20;

    private const int LeastTileSize = 64;

    // The tiles of a picture too large for one.
    private static readonly long MostHeldBytes = Array.MaxLength;

    private const int DefaultTileSize = 4096;

    private const int MostLevels = 32;

    private static readonly ImageFormatInfo Info = new(
        "jpeg2000",
        "JPEG 2000",
        ["image/jp2", "image/j2c", "image/jph", "image/jphc"],
        [".jp2", ".j2k", ".j2c", ".jpc", ".jph", ".jhc"]
    );

    private static readonly PixelFormat[] EncodableFormats =
    [
        PixelFormat.Gray8,
        PixelFormat.Gray16,
        PixelFormat.GrayAlpha8,
        PixelFormat.GrayAlpha16,
        PixelFormat.Rgb8,
        PixelFormat.Rgb16,
        PixelFormat.Rgba8,
        PixelFormat.Rgba16,
        PixelFormat.Bgra8,
        PixelFormat.Bgra16,
    ];

    /// <summary>Creates the codec; it holds no state.</summary>
    public Jpeg2000Codec() { }

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.Encode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => EncodableFormats;

    /// <summary>
    /// The metadata a JP2 file holds: the ICC profile, and EXIF and XMP in the boxes other software writes them in. A bare
    /// codestream holds none.
    /// </summary>
    public MetadataSupport MetadataSupport => MetadataSupport.IccProfile | MetadataSupport.Exif | MetadataSupport.Xmp;

    /// <inheritdoc />
    public int SniffLength => Jp2Boxes.SniffLength;

    /// <summary>
    /// Whether <paramref name="header"/> starts with the signature box of the JPEG 2000 family of files, or with a
    /// codestream's SOC and SIZ markers.
    /// </summary>
    /// <param name="header">The first bytes of the source.</param>
    /// <returns>True for either.</returns>
    public bool Sniff(ReadOnlySpan<byte> header) => Jp2Boxes.IsJpeg2000(header);

    /// <summary>
    /// Describes the picture from the file's boxes and the headers of its codestream and tile-parts, without decoding a
    /// sample.
    /// </summary>
    /// <param name="source">The encoded file.</param>
    /// <param name="limits">The limits to enforce.</param>
    /// <param name="cancellationToken">Checked for each box and marker segment.</param>
    /// <returns>
    /// The description: <see cref="ImageInfo.BitsPerSample"/> is the depth of the deepest component delivered, for a
    /// palette picture that of its indices, and <see cref="ImageInfo.Orientation"/> the EXIF block's.
    /// </returns>
    /// <exception cref="MalformedFileException">
    /// The boxes or the main header cannot be read, no tile is there, or no component delivered has a sample in the picture.
    /// </exception>
    /// <exception cref="UnsupportedFormatException">
    /// The codestream needs an extension of ITU-T T.801, mixes both block coders or has samples of more than 31 bits, its
    /// YCbCr components differ in depth or have more than 16 bits, or the file is another kind of the family, such as
    /// Motion JPEG 2000 or JPM.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">The picture, its headers or its metadata pass <paramref name="limits"/>.</exception>
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        return Picture.Open(source, limits, [], cancellationToken).Info;
    }

    /// <summary>
    /// Decodes the picture into <paramref name="sink"/> in the format <see cref="Identify"/> names, or for a CIELab picture
    /// in the one of it, <see cref="PixelFormat.Rgb16"/> and <see cref="PixelFormat.Rgb8"/> that an
    /// <see cref="IFormatChoosingSink"/> takes. For
    /// <see cref="DecodeRequest.TargetSize"/> it is halved as often as that size and every tile allow and every component
    /// keeps a sample; the reduced picture is what the codestream stores, not a resampling. <see cref="DecodeRequest.Region"/> decodes only the tiles and the
    /// code-blocks the region needs.
    /// </summary>
    /// <param name="source">The encoded file.</param>
    /// <param name="request">Frame 0, a region or a target size, and the limits.</param>
    /// <param name="sink">Receives the header and the rows, a row of tiles at a time.</param>
    /// <param name="cancellationToken">Checked for each marker segment, tile, code-block and band of rows.</param>
    /// <returns>What <see cref="Identify"/> returns, with the warnings of the decode.</returns>
    /// <exception cref="ArgumentException">The request has both a region and a target size.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The frame is not 0, or the region misses the picture.</exception>
    /// <exception cref="MalformedFileException">
    /// The boxes or the main header cannot be read, no tile is there, or no component delivered has a sample in the picture.
    /// </exception>
    /// <exception cref="UnsupportedFormatException">The picture uses a feature <see cref="Identify"/> refuses.</exception>
    /// <exception cref="ImageLimitExceededException">
    /// A limit is passed: <see cref="DecodeLimits.MaxDecompressedBytes"/> by a row of tiles, which holds every sample in
    /// 32 bits, or 32 times <see cref="DecodeLimits.MaxPixels"/> by the samples of all components together.
    /// </exception>
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentOutOfRangeException.ThrowIfNotEqual(request.Frame, 0);
        request.RefuseRegionWithTargetSize();

        List<DecodeWarning> warnings = [];
        Picture picture = Picture.Open(source, request.Limits, warnings, cancellationToken);
        int reduction = request.TargetSize is { } target ? picture.ReductionFor(target) : 0;
        SizeI size = picture.Mapping.ReducedSize(picture.Header, reduction);
        var whole = new RectI(0, 0, size.Width, size.Height);
        RectI extent = request.Region is { } region ? RectI.Intersect(region, whole) : whole;
        if (extent.IsEmpty)
            throw new ArgumentOutOfRangeException(
                nameof(request),
                $"The region {request.Region} misses the {size.Width}x{size.Height} picture."
            );

        using var rows = new RowWriter(picture, reduction, size, extent, sink, cancellationToken);
        Jpeg2000Decoder.Decode(
            source,
            picture.Index,
            new ComponentRequest(
                reduction,
                request.Region is null ? null : picture.Mapping.GridArea(picture.Header, extent),
                picture.Mapping.Components
            ),
            request.Limits,
            warnings,
            rows.Write,
            cancellationToken
        );
        return picture.Info with { Warnings = warnings };
    }

    /// <summary>
    /// Encodes one frame as a JP2 file or a bare codestream: gray or RGB with or without straight alpha, 8 or 16 bits a
    /// sample. Without ratios or decibels in the options the encode is lossless. A JP2 file states the ICC profile, or
    /// else sRGB or gray, names the alpha channel, and holds the EXIF block, stamped with the frame's orientation, and the
    /// XMP packet; IPTC has no box and is left out.
    /// </summary>
    /// <remarks>
    /// Options that are not <see cref="Jpeg2000EncoderOptions"/> encode with its defaults and their own metadata. A JP2
    /// file is held in memory until it is whole. A bare codestream is written a tile at a time, so of two frames the
    /// second is refused after the first was written. A picture of over 65,535 pixels a side is written, but reading it takes
    /// <see cref="DecodeLimits"/> above the defaults.
    /// </remarks>
    /// <param name="frames">One frame, in one of <see cref="EncodeFormats"/>.</param>
    /// <param name="output">Receives the file; it is not sought.</param>
    /// <param name="options">The container, the quality, the tiles and the metadata.</param>
    /// <param name="cancellationToken">Checked for each tile, code-block and band of rows.</param>
    /// <exception cref="ArgumentException">
    /// There is no frame or more than one, the frame is outside <see cref="EncodeFormats"/>, an option is outside its range
    /// or cuts the picture into more than 65,535 tiles, the ICC profile is not one for the frame's gray or RGB pixels, or a
    /// bare codestream would lose an alpha channel, an ICC profile, EXIF, XMP or an orientation. Also when the codestream of
    /// a JP2 file would pass 2 GiB, found only as it is coded: a bare codestream has no such limit.
    /// </exception>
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
        Jpeg2000EncoderOptions own =
            options as Jpeg2000EncoderOptions ?? new Jpeg2000EncoderOptions { Metadata = options.Metadata };
        using IEnumerator<EncodeFrame> frame = frames.GetEnumerator();
        if (!frame.MoveNext())
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        PixelBuffer buffer = frame.Current.Buffer;
        if (Array.IndexOf(EncodableFormats, buffer.Format) < 0)
            throw new ArgumentException(
                $"JPEG 2000 encodes {string.Join(", ", (IEnumerable<PixelFormat>)EncodableFormats)}, not {buffer.Format}.",
                nameof(frames)
            );
        var size = new SizeI(buffer.Width, buffer.Height);
        CodestreamParameters parameters = Parameters(size, own);
        Jp2File file = Describe(buffer, own);

        if (own.Container == Jpeg2000Container.Codestream)
        {
            Code(output, 0);
            RefuseSecondFrame();
            return;
        }

        CodestreamComponent[] components = SampleSource.Components(buffer.Format);
        var whole = new RectI(0, 0, size.Width, size.Height);
        var header = new CodestreamHeader(whole, whole, components);
        // A ratio is the picture's: the profile and the metadata come on top of it, or an ordinary EXIF block would leave a
        // small picture no bytes.
        using var before = new MemoryStream();
        Jp2Boxes.WriteBefore(before, header, file with { Colour = NamedColour(buffer), Exif = null, Xmp = null }, 0);
        using var codestream = new HeldCodestream(MostHeldBytes);
        long length = Code(codestream, before.Length);
        RefuseSecondFrame();
        Jp2Boxes.WriteBefore(output, header, file, length);
        codestream.WriteTo(output);

        long Code(Stream target, long precedingBytes) =>
            Jpeg2000Encoder.Encode(
                target,
                size,
                SampleSource.Components(buffer.Format),
                CopySamples,
                parameters,
                precedingBytes,
                cancellationToken
            );

        void CopySamples(int component, RectI area, Span<int> samples)
        {
            const int RowsPerCheck = 256;
            for (int y = 0; y < area.Height; y += RowsPerCheck)
            {
                Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.Rows, area.Y + y, cancellationToken);
                int rows = Math.Min(RowsPerCheck, area.Height - y);
                var band = new RectI(area.X, area.Y + y, area.Width, rows);
                SampleSource.CopyComponent(buffer, component, band, samples.Slice(y * area.Width, rows * area.Width));
            }
        }

        // Checked only after the encode: the caller may reuse the first frame's buffer once the enumerator advances.
        void RefuseSecondFrame()
        {
            if (frame.MoveNext())
                throw new ArgumentException("JPEG 2000 encodes a single frame.", nameof(frames));
        }
    }

    // The codestream of a JP2 file, held until its length can be written before it.
    internal sealed class HeldCodestream(long mostBytes) : MemoryStream
    {
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Check(buffer.Length);
            base.Write(buffer);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Check(count);
            base.Write(buffer, offset, count);
        }

        public override void WriteByte(byte value)
        {
            Check(1);
            base.WriteByte(value);
        }

        private void Check(int count)
        {
            if (Position + count > mostBytes)
                throw new ArgumentException(
                    $"The JPEG 2000 codestream passes {mostBytes} bytes, more than a JP2 file is held for; write it as a bare codestream ({nameof(Jpeg2000Container)}.{nameof(Jpeg2000Container.Codestream)})."
                );
        }
    }

    // What an encode asks of the codestream. Throws ArgumentException for options outside their documented ranges.
    internal static CodestreamParameters Parameters(SizeI size, Jpeg2000EncoderOptions options)
    {
        Require(Enum.IsDefined(options.Container), $"{options.Container} is not a JPEG 2000 container.");
        Require(Enum.IsDefined(options.Progression), $"{options.Progression} is not a JPEG 2000 progression.");
        Require(options.Levels is >= 0 and <= MostLevels, $"A picture is halved 0 to {MostLevels} times, not {options.Levels}.");
        Require(
            options.TileSize is 0 or >= LeastTileSize,
            $"A tile side is at least {LeastTileSize} pixels, or 0 for one tile, not {options.TileSize}."
        );
        IReadOnlyList<double> ratios = options.CompressionRatios;
        IReadOnlyList<double> decibels = options.PeakSignalToNoise;
        Require(
            ratios.Count == 0 || decibels.Count == 0,
            $"The layers are given by {nameof(options.CompressionRatios)} or by {nameof(options.PeakSignalToNoise)}, not both."
        );
        for (int i = 0; i < ratios.Count; i++)
            Require(
                double.IsFinite(ratios[i]) && ratios[i] >= 1 && (i == 0 || ratios[i] < ratios[i - 1]),
                "The compression ratios are at least 1 and strictly decreasing."
            );
        Require(
            ratios.Count == 0 || ratios[^1] > 1 || options.Reversible,
            $"A ratio of 1 stores the picture exactly, which needs {nameof(options.Reversible)}."
        );
        for (int i = 0; i < decibels.Count; i++)
            Require(
                double.IsFinite(decibels[i]) && decibels[i] > 0 && (i == 0 || decibels[i] > decibels[i - 1]),
                "The decibels are over 0 and strictly increasing."
            );

        int side =
            options.TileSize > 0 ? options.TileSize
            : (long)size.Width * size.Height > Jpeg2000Encoder.MostTilePixels ? DefaultTileSize
            : 0;
        SizeI tile = side == 0 ? size : new SizeI(side, side);
        int shorter = Math.Min(Math.Min(tile.Width, size.Width), Math.Min(tile.Height, size.Height));
        return new CodestreamParameters
        {
            Ratios = [.. ratios.Select(ratio => (float)ratio)],
            Decibels = [.. decibels.Select(value => (float)value)],
            Reversible = options.Reversible || (ratios.Count == 0 && decibels.Count == 0),
            Levels = Math.Min(options.Levels, BitOperations.Log2((uint)shorter)),
            TileSize = tile,
            Progression = options.Progression,
        };

        static void Require(bool condition, string message)
        {
            if (!condition)
                throw new ArgumentException(message, nameof(options));
        }
    }

    private static Jp2Colour NamedColour(PixelBuffer buffer) =>
        new(buffer.Format.ColorModel == ColorModel.Gray ? Jp2ColourSpace.Gray : Jp2ColourSpace.Srgb);

    // What stands around the codestream. Throws ArgumentException for what the container cannot hold.
    private static Jp2File Describe(PixelBuffer buffer, Jpeg2000EncoderOptions options)
    {
        bool gray = buffer.Format.ColorModel == ColorModel.Gray;
        bool alpha = buffer.Format.AlphaMode != AlphaMode.None;
        byte[]? profile = options.Metadata?.IccProfile is { Length: > 0 } icc ? icc : null;
        byte[]? exif = ExifOrientation.Stamp(options.Metadata?.Exif, buffer.Orientation) is { Length: > 0 } stamped
            ? stamped
            : null;
        byte[]? xmp = options.Metadata?.Xmp is { Length: > 0 } packet ? packet : null;
        if (options.Container == Jpeg2000Container.Codestream && (alpha || (profile ?? exif ?? xmp) is not null))
            throw new ArgumentException(
                "A bare JPEG 2000 codestream holds no alpha channel, ICC profile, EXIF, XMP or orientation; write a JP2 file.",
                nameof(options)
            );
        if (profile is not null && !SampleMapping.Describes(profile, gray ? ColorModel.Gray : ColorModel.Rgb))
            throw new ArgumentException(
                $"The ICC profile does not describe {(gray ? "gray" : "RGB")} pixels, which a JP2 file's profile must.",
                nameof(options)
            );

        int colours = gray ? 1 : 3;
        return new Jp2File
        {
            IsContainer = true,
            CodestreamOffset = 0,
            CodestreamLength = 0,
            Colour = profile is not null ? new Jp2Colour(Jp2ColourSpace.Icc, profile) : NamedColour(buffer),
            Definitions = alpha
                ?
                [
                    .. Enumerable.Range(0, colours).Select(c => new Jp2ChannelDefinition(c, Jp2ChannelKind.Colour, c + 1)),
                    new Jp2ChannelDefinition(colours, Jp2ChannelKind.Opacity, 0),
                ]
                : [],
            Exif = exif,
            Xmp = xmp,
        };
    }

    // An opened file: its boxes, its codestream's headers and how its samples become pixels.
    private sealed record Picture(Jp2File File, CodestreamIndex Index, SampleMapping Mapping)
    {
        internal CodestreamHeader Header => Index.Header;

        internal ImageInfo Info { get; } =
            new()
            {
                FormatId = Jpeg2000Codec.Info.Id,
                Width = Mapping.Size.Width,
                Height = Mapping.Size.Height,
                PixelFormat = Mapping.Format,
                BitsPerSample = Mapping.Components.Max(component => Index.Header.Components[component].Precision),
                FrameCount = 1,
                Orientation = File.Exif is null ? 1 : ExifOrientation.Read(File.Exif),
                IccProfile = Mapping.Profile,
                Exif = File.Exif,
                Xmp = File.Xmp,
            };

        internal static Picture Open(
            IByteSource source,
            DecodeLimits limits,
            List<DecodeWarning> warnings,
            CancellationToken cancellationToken
        )
        {
            Jp2File file = Jp2Boxes.Read(source, limits, warnings, cancellationToken);
            CodestreamIndex index = CodestreamReader.Read(
                source,
                file.CodestreamOffset,
                file.CodestreamLength,
                limits,
                warnings,
                cancellationToken
            );
            return new Picture(file, index, SampleMapping.Create(index.Header, file, warnings));
        }

        // The most halvings that every tile has, that leave the picture at least as large as target and that take from no
        // component its last sample.
        internal int ReductionFor(SizeI target)
        {
            int reduction = 0;
            while (reduction < Index.LeastLevels)
            {
                SizeI size = Mapping.ReducedSize(Header, reduction + 1);
                if (size.Width < target.Width || size.Height < target.Height || !Mapping.KeepsSamples(Header, reduction + 1))
                    break;
                reduction++;
            }
            return reduction;
        }
    }

    // Maps the decoder's bands to rows of pixels and hands them to the sink, in bands of its own.
    private sealed class RowWriter : IDisposable
    {
        private readonly Picture _picture;
        private readonly SampleMapping _mapping;
        private readonly int _reduction;
        private readonly SizeI _size;
        private readonly RectI _extent;
        private readonly IPixelSink _sink;
        private readonly CancellationToken _cancellationToken;
        private readonly int _stride;
        private readonly int _bandRows;
        private byte[]? _pixels;
        private int _row;

        internal RowWriter(
            Picture picture,
            int reduction,
            SizeI size,
            RectI extent,
            IPixelSink sink,
            CancellationToken cancellationToken
        )
        {
            _picture = picture;
            _mapping = Choose(picture.Mapping, sink);
            _reduction = reduction;
            _size = size;
            _extent = extent;
            _sink = sink;
            _cancellationToken = cancellationToken;
            _stride = extent.Width * _mapping.Format.BytesPerPixel(0);
            _bandRows = Math.Min(Math.Clamp(BandBytes / _stride, 1, BandRows), extent.Height);
            _row = extent.Y;
        }

        internal void Write(ReadOnlySpan<ComponentBand> bands)
        {
            // The decoder has checked its limits by its first call, so a picture they refuse does not begin.
            if (_pixels is null)
            {
                _pixels = CodecBuffers.Rent(_stride * _bandRows);
                _sink.Begin(new ImageHeader(_size, _mapping.Format, _picture.Info.Orientation, _mapping.Profile, _extent));
            }

            int end = Math.Min(_mapping.CompletedRows(bands, _picture.Header, _reduction), _extent.Bottom);
            while (_row < end)
            {
                Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.Rows, _row, _cancellationToken);
                int count = Math.Min(_bandRows, end - _row);
                for (int i = 0; i < count; i++)
                    _mapping.MapRow(
                        bands,
                        _picture.Header,
                        _picture.File,
                        _reduction,
                        _extent.X,
                        _row + i,
                        _extent.Width,
                        _pixels.AsSpan(i * _stride, _stride)
                    );
                _sink.WriteRows(0, _row - _extent.Y, count, _pixels.AsSpan(0, count * _stride), _stride);
                _row += count;
            }
        }

        public void Dispose()
        {
            if (_pixels is not null)
                CodecBuffers.Return(_pixels);
            _pixels = null;
        }

        private static SampleMapping Choose(SampleMapping mapping, IPixelSink sink)
        {
            IReadOnlyList<PixelFormat> offers = mapping.Offers;
            if (offers.Count == 1 || sink is not IFormatChoosingSink chooser)
                return mapping;
            PixelFormat chosen = chooser.ChooseFormat(mapping.Format, offers);
            return offers.Contains(chosen) ? mapping with { Format = chosen } : mapping;
        }
    }
}
