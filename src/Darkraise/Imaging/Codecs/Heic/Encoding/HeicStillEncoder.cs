using System.Buffers.Binary;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Codecs.Heif.Writing;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Heic.Encoding;

// One frame to a HEIC file: planes, pictures, container.
internal static class HeicStillEncoder
{
    internal static readonly PixelFormat[] Formats =
    [
        PixelFormat.Gray8,
        PixelFormat.Gray16,
        PixelFormat.Rgb8,
        PixelFormat.Rgba8,
        PixelFormat.Rgb16,
        PixelFormat.Rgba16,
    ];

    // The longest side of a grid's tile, and the most tiles a grid has along a side.
    internal const int MaxTileSide = 4096;
    private const int MaxTiles = 256;

    // A NAL unit's length as the item's data holds it before the unit.
    private const int LengthBytes = 4;

    // BT.601's matrix_coefficients, which the planes are made with.
    private const int Matrix = 6;

    // The HEVC QP of a quality: (100 - quality) / 2, so 100 is QP 0 and 0 is QP 50.
    internal static int Qp(int quality) => (100 - quality) / 2;

    // Encodes the one frame's pixels and metadata and writes the whole file to output in one pass, only after every picture
    // is coded, so a failure or a cancellation writes nothing. Alpha is coded as a 4:0:0 auxiliary picture and left out when
    // every sample is opaque. Throws ArgumentException when there is no frame or more than one and, before any plane is
    // allocated, when the frame's format is none of Formats, a grid would need more than 256 columns or rows, a plane would
    // pass the largest array or the EXIF block holds no TIFF header. finished is a test's, as HevcPictureEncoder.Encode's: it
    // gets the colour's tiles in raster order, then the alpha's, and copies what it keeps, because the next tile takes a
    // tile's memory.
    internal static void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        HeicEncoderOptions options,
        CancellationToken cancellationToken,
        Action<HevcEncoderPicture>? finished = null
    )
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        using IEnumerator<EncodeFrame> frame = frames.GetEnumerator();
        if (!frame.MoveNext())
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        PixelBuffer source = frame.Current.Buffer;
        if (Array.IndexOf(Formats, source.Format) < 0)
            throw new ArgumentException($"HEIC encodes {string.Join(", ", Formats)}, not {source.Format}.", nameof(frames));
        HeifStill still = Code(source, nameof(frames), options, finished, cancellationToken);

        // Checked only now: the caller may reuse the first frame's buffer once the enumerator advances.
        if (frame.MoveNext())
            throw new ArgumentException("HEIC encodes a single frame.", nameof(frames));
        HeifStillWriter.Write(output, still, cancellationToken);
    }

    private static HeifStill Code(
        PixelBuffer source,
        string paramName,
        HeicEncoderOptions options,
        Action<HevcEncoderPicture>? finished,
        CancellationToken cancellationToken
    )
    {
        var size = new SizeI(source.Width, source.Height);
        SizeI tile = TileSize(size.Width, size.Height, paramName);
        ImageMetadata? metadata = options.Metadata;
        byte[]? exif = ExifOrientation.Stamp(metadata?.Exif, source.Orientation);
        if (exif is { Length: > 0 })
            HeifStillWriter.TiffHeader(exif);

        int bitDepth = options.BitDepth ?? (source.Format.SampleType == SampleType.UInt16 ? 10 : 8);
        HevcSearchEffort effort = options.Fast ? HevcSearchEffort.Fast : HevcSearchEffort.Slow;
        HeicPlanes planes = ToPlanes(source, bitDepth, cancellationToken);
        var settings = new HevcEncoderSettings(bitDepth, Qp(options.Quality), effort);
        HeifCodedImage colour = EncodeImage(planes, size, tile, settings, finished, cancellationToken);
        HeifCodedImage? alpha = null;
        if (planes.Alpha is { } samples)
        {
            HeicPlanes alphaPlanes = new(planes.Width, planes.Height, samples, null, null, null);
            HevcEncoderSettings alphaSettings = settings with { Qp = Qp(options.AlphaQuality ?? options.Quality) };
            alpha = EncodeImage(alphaPlanes, size, tile, alphaSettings, finished, cancellationToken);
        }

        return new HeifStill
        {
            Brands = Brands(colour, hasCleanAperture: size != new SizeI(planes.Width, planes.Height)),
            Colour = colour,
            Alpha = alpha,
            AlphaUrn = HeifAuxiliaryItem.HevcAlphaUrn,
            Nclx = Nclx(metadata?.IccProfile),
            Icc = metadata?.IccProfile,
            Exif = exif,
            Xmp = metadata?.Xmp,
            Orientation = source.Orientation,
        };
    }

    // BT.709's primaries and the sRGB transfer, or neither named when a profile says what the colours are. The matrix and
    // the range are the planes' own either way.
    private static HeifColourBox Nclx(byte[]? icc) =>
        icc is { Length: > 0 }
            ? new HeifColourBox(2, 2, Matrix, FullRange: true)
            : new HeifColourBox(1, 13, Matrix, FullRange: true);

    // The size every tile of a picture of these sides has: the picture's own, made even, when one coded picture holds it
    // (its sides, rounded up to multiples of eight, within HevcLevels), else a grid's. A grid has ceil(side / MaxTileSide)
    // tiles along a side, each the smallest multiple of 64 that lets them cover it, so 64 to MaxTileSide samples.
    // Throws ArgumentException for paramName when a side would need more than 256 tiles, which is what a grid's bytes
    // hold, or the luma plane more samples than the largest array.
    internal static SizeI TileSize(int width, int height, string paramName)
    {
        if ((long)Even(width) * Even(height) > Array.MaxLength)
        {
            throw new ArgumentException(
                $"The planes of a {width}x{height} picture, with even sides, pass the largest array.",
                paramName
            );
        }

        long codedWidth = (width + 7L) & ~7L;
        long codedHeight = (height + 7L) & ~7L;
        bool isOnePicture =
            Math.Max(codedWidth, codedHeight) <= HevcLevels.MaxSide && codedWidth * codedHeight <= HevcLevels.MaxSamples;
        return isOnePicture
            ? new SizeI(Even(width), Even(height))
            : new SizeI(TileSide(width, paramName), TileSide(height, paramName));
    }

    private static int TileSide(int side, string paramName)
    {
        int count = Tiles(side, MaxTileSide);
        if (count > MaxTiles)
        {
            throw new ArgumentException(
                $"A HEIC grid has at most {MaxTiles} tiles of {MaxTileSide} samples a side, too few for {side} samples.",
                paramName
            );
        }

        return (Tiles(side, count) + 63) & ~63;
    }

    // side / part, rounded up.
    private static int Tiles(int side, int part) => ((side - 1) / part) + 1;

    // The planes a picture of source is coded from, extended to even sides by repeating the last column and row: BT.601
    // full range, chroma averaged over 2x2 samples. Alpha is straight. Every plane is allocated with AllocationHook.Allocate.
    internal static HeicPlanes ToPlanes(PixelBuffer source, int bitDepth, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        int width = Even(source.Width);
        int height = Even(source.Height);
        long samples = (long)width * height;
        bool isGray = source.Format.ColorModel == ColorModel.Gray;
        ushort[] y = AllocationHook.Allocate<ushort>(samples);
        ushort[]? cb = isGray ? null : AllocationHook.Allocate<ushort>(samples / 4);
        ushort[]? cr = isGray ? null : AllocationHook.Allocate<ushort>(samples / 4);
        var conversion = new RgbToYuvSettings(bitDepth, 1, 1, Matrix, FullRange: true);
        RgbToYuv.Convert(source, conversion, y, width, cb, cr, width / 2, cancellationToken);
        Extend(y, width, source);

        ushort[]? alpha = null;
        if (source.Format.AlphaMode != AlphaMode.None)
        {
            alpha = AllocationHook.Allocate<ushort>(samples);
            if (RgbToYuv.ConvertAlpha(source, bitDepth, alpha, width, cancellationToken))
                Extend(alpha, width, source);
            else
                alpha = null;
        }

        return new HeicPlanes(width, height, y, cb, cr, alpha);
    }

    // Chroma needs none of this: its planes hold the source's sides halved and rounded up.
    private static void Extend(ushort[] plane, int width, PixelBuffer source)
    {
        if (source.Width < width)
        {
            for (int y = 0; y < source.Height; y++)
            {
                Span<ushort> row = plane.AsSpan(y * width, width);
                row[^1] = row[^2];
            }
        }

        if ((source.Height & 1) != 0)
            plane.AsSpan((source.Height - 1) * width, width).CopyTo(plane.AsSpan(source.Height * width));
    }

    private static int Even(int side) => side + (side & 1);

    // Codes the planes' Y, Cb and Cr in tiles of one size, whose parameter sets are therefore one, in the memory of one.
    internal static HeifCodedImage EncodeImage(
        HeicPlanes planes,
        SizeI size,
        SizeI tile,
        HevcEncoderSettings settings,
        Action<HevcEncoderPicture>? finished,
        CancellationToken cancellationToken
    )
    {
        int columns = Tiles(planes.Width, tile.Width);
        var tiles = new byte[columns * Tiles(planes.Height, tile.Height)][];
        byte[] configuration = [];
        var encoder = new HevcPictureEncoder(settings);
        for (int index = 0; index < tiles.Length; index++)
        {
            (int row, int column) = Math.DivRem(index, columns);
            HevcEncoderInput input = Tile(planes, tile, column * tile.Width, row * tile.Height);
            HevcEncodedPicture picture = encoder.Encode(input, cancellationToken, finished);
            if (index == 0)
                configuration = HevcParameterSets.Configuration(picture);
            tiles[index] = Sample(picture.Slice);
        }

        int channels = planes.Cb is null ? 1 : 3;
        return new HeifCodedImage("hvc1", "hvcC", configuration, tiles, columns, tile, size, settings.BitDepth, channels);
    }

    // The tile at (x, y) as a view, whose last column and row stand for what lies past the planes.
    private static HevcEncoderInput Tile(HeicPlanes planes, SizeI tile, int x, int y) =>
        new(
            tile.Width,
            tile.Height,
            Math.Min(tile.Width, planes.Width - x),
            Math.Min(tile.Height, planes.Height - y),
            planes.Y,
            (y * planes.Width) + x,
            planes.Width,
            planes.Cb,
            planes.Cr,
            (y / 2 * (planes.Width / 2)) + (x / 2),
            planes.Width / 2
        );

    private static byte[] Sample(byte[] slice)
    {
        byte[] sample = AllocationHook.Allocate<byte>((long)LengthBytes + slice.Length);
        BinaryPrimitives.WriteInt32BigEndian(sample, slice.Length);
        slice.CopyTo(sample, LengthBytes);
        return sample;
    }

    // heic promises Main or Main Still Picture. MIAF's basic files have no clean aperture.
    private static string[] Brands(HeifCodedImage colour, bool hasCleanAperture)
    {
        string major = colour is { Depth: 8, Channels: 3 } ? "heic" : "heix";
        return hasCleanAperture ? [major, major, "mif1"] : [major, major, "mif1", "miaf"];
    }
}
