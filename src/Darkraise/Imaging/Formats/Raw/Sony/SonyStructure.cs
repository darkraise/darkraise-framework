// Origin: https://dechifro.org/dcraw/dcraw.c (apply_tiff, identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Sony;

/// <summary>How the samples of a Sony file are compressed.</summary>
internal enum SonyForm
{
    /// <summary>They are not: <see cref="SonyStructure.Packed"/> says how they lie.</summary>
    Uncompressed,

    /// <summary><see cref="SonyDecoder.DecodeColumns"/>.</summary>
    Columns,

    /// <summary><see cref="SonyDecoder.DecodeBlocks"/>.</summary>
    Blocks,

    /// <summary><see cref="SonyTiles"/>.</summary>
    Tiles,
}

/// <summary>How an ARW or SR2 file stores its picture. Reading it allocates nothing of the picture's size.</summary>
internal sealed class SonyStructure
{
    private const int LowDepth = 12;
    private const int HighDepth = 14;

    private readonly IByteSource _source;
    private readonly VendorTiff _tiff;
    private long _tileBytes;

    private SonyStructure(IByteSource source, VendorTiff tiff, RawDecodeContext context)
    {
        _source = source;
        _tiff = tiff;
        switch (tiff.Model)
        {
            case "DSC-F828":
                throw new UnsupportedFormatException("The Sony DSC-F828's sensor of four colours is not read.");
            case "DSC-V3":
                throw new UnsupportedFormatException("The Sony DSC-V3's encrypted SRF files are not read.");
            case SonyMinolta.Model:
                ReadA100(context);
                break;
            default:
                Picture = tiff.Picture ?? throw new UnsupportedFormatException("The Sony file has no raw picture.");
                ReadPicture(Picture, context);
                break;
        }

        // A compressed form spends a bit or more on every sample; the uncompressed ones are checked by their rows.
        if (Form == SonyForm.Columns && Stream.Length * 8 < (long)Width * Height)
        {
            throw new MalformedFileException(
                $"The {Width}x{Height} Sony raw picture has {Stream.Length} bytes, less than a bit a sample."
            );
        }

        Crop = ReadCrop();
    }

    /// <summary>The directory of the picture; null for the A100, whose files have none.</summary>
    public TiffIfd? Picture { get; }

    public int Width { get; private set; }

    public int Height { get; private set; }

    public SonyForm Form { get; private set; }

    /// <summary>The samples of every form but <see cref="SonyForm.Tiles"/>.</summary>
    public RawStream Stream { get; private set; }

    public PackedLayout? Packed { get; private set; }

    public SonyTiles? Tiles { get; private set; }

    /// <summary>The bits of a sample once it is decoded, 12 or 14.</summary>
    public int Bits { get; private set; }

    public RawMosaic Mosaic { get; private set; } = new(2, 2, [0, 1, 1, 2]);

    public RectI ActiveArea { get; private set; }

    public RectI Crop { get; }

    /// <summary>The gains the A100's own structure states.</summary>
    public double[] A100Gains { get; private set; } = [];

    /// <exception cref="UnsupportedFormatException">The picture is stored in a form that is not read; the message names it.</exception>
    /// <exception cref="MalformedFileException">The file contradicts itself.</exception>
    /// <exception cref="ImageLimitExceededException">The picture passes a limit.</exception>
    public static SonyStructure Read(IByteSource source, VendorTiff tiff, RawDecodeContext context) => new(source, tiff, context);

    /// <summary>The name Sony gives the camera. Hasselblad sold five of them under other names, with files that differ in them alone.</summary>
    public static string CameraName(VendorTiff tiff) =>
        (tiff.Make, tiff.Model) switch
        {
            ("Hasselblad", "Lunar") => "NEX-7",
            ("Hasselblad", "HV") => "SLT-A99",
            ("Hasselblad", "Lusso") => "ILCE-7R",
            ("Hasselblad", "Stellar") => "DSC-RX100",
            ("Hasselblad", "Stellar II") => "DSC-RX100M2",
            _ => tiff.Model,
        };

    /// <summary>Refuses samples that a decode may not read; before the frame is rented.</summary>
    /// <exception cref="ImageLimitExceededException">They take more than MaxInputBytes.</exception>
    public void CheckBytes(DecodeLimits limits)
    {
        long bytes = Form == SonyForm.Tiles ? _tileBytes : Stream.Length;
        if (bytes > limits.MaxInputBytes)
        {
            throw new ImageLimitExceededException(
                $"The Sony raw samples take {bytes} bytes; a decode may read {limits.MaxInputBytes}."
            );
        }
    }

    private void ReadA100(RawDecodeContext context)
    {
        const int StatedWidth = 3880;
        const int MostBytesPerSample = 4;
        SonyMinolta file = SonyMinolta.Read(_source, _tiff);
        if (file.Width != StatedWidth)
            throw new UnsupportedFormatException($"A DSLR-A100's raw picture of {file.Width} columns is not read.");

        // It has a column more than it states, and its last row is dark.
        Width = file.Width + 1;
        Height = file.Height;
        context.Limits.CheckImage(Width, Height);
        Form = SonyForm.Columns;
        Bits = LowDepth;
        long most = (long)Width * Height * MostBytesPerSample;
        Stream = new RawStream(file.Offset, Math.Min(_source.Length - file.Offset, most), LowDepth);
        ActiveArea = new RectI(0, 0, Width, Math.Max(Height - 1, 1));
        Mosaic = new RawMosaic(2, 2, [1, 0, 2, 1]);
        A100Gains = file.Gains;
    }

    private void ReadPicture(TiffIfd picture, RawDecodeContext context)
    {
        const ushort Photometric = 262;
        const ushort SamplesPerPixel = 277;
        const long YCbCr = 6;
        Width = _tiff.Side(picture, 256);
        Height = _tiff.Side(picture, 257);
        context.Limits.CheckImage(Width, Height);
        long samples = Number(picture, SamplesPerPixel);
        if (Number(picture, Photometric) == YCbCr || samples == 3)
            throw new UnsupportedFormatException("Sony's lossless raw files of the sizes M and S (YCbCr) are not read.");
        if (samples > 1)
            throw new UnsupportedFormatException($"A Sony raw picture of {samples} samples a pixel is not read.");

        long bits = Number(picture, 258);
        switch (Number(picture, 259))
        {
            case 0 or 1:
                ReadStrip(picture);
                RequireWords(bits);
                break;
            case 6 or 7:
                ReadTiles(picture, bits);
                break;
            case 32766:
                throw new UnsupportedFormatException(
                    "Sony's lossy raw compression of 2025 (TIFF compression 32766) is not read."
                );
            case 32767:
                ReadStrip(picture);
                ReadForm(bits, context);
                break;
            case var other:
                throw new UnsupportedFormatException($"Sony raw samples of TIFF compression {other} are not read.");
        }

        Mosaic = ReadPattern(picture);
        ActiveArea = SonyArea.Read(CameraName(_tiff), Width, Height);
    }

    // One number for the two compressions and for packed samples; the bytes of a row tell them apart.
    private void ReadForm(long bits, RawDecodeContext context)
    {
        long pixels = (long)Width * Height;
        if (Stream.Length == pixels)
        {
            (Form, Bits) = (SonyForm.Blocks, HighDepth);
        }
        else if (Stream.Length == pixels * 2)
        {
            RequireWords(bits);
        }
        else if (Stream.Length * 8 == pixels * LowDepth)
        {
            Bits = LowDepth;
            Packed = new PackedLayout(Stream.Offset, ((long)Width * LowDepth + 7) / 8, LowDepth, 3) { ColumnSwap = 1 };
        }
        else
        {
            // Eight rows more than the file states.
            const int SpareRows = 8;
            Height += SpareRows;
            context.Limits.CheckImage(Width, Height);
            (Form, Bits) = (SonyForm.Columns, LowDepth);
            if (bits != LowDepth)
                throw new UnsupportedFormatException($"Compressed Sony raw samples of {bits} bits are not read.");
        }
    }

    private void RequireWords(long bits)
    {
        if (Stream.Length != (long)Width * Height * 2)
        {
            throw new UnsupportedFormatException(
                $"Uncompressed Sony raw samples of {bits} bits in {Stream.Length} bytes for {Width}x{Height} are not read."
            );
        }

        // The DSC-R1's words are the only ones in the other order; its files do not say so.
        const int WidthOfR1 = 3984;
        Bits = HighDepth;
        Packed = new PackedLayout(Stream.Offset, 2L * Width, 16, 1)
        {
            IsWords = true,
            BigEndianWords = Width == WidthOfR1 || !_tiff.Reader.LittleEndian,
        };
    }

    private void ReadStrip(TiffIfd picture)
    {
        const ushort StripOffsets = 273;
        const ushort StripByteCounts = 279;
        if (_tiff.Values(picture, StripOffsets) is not [var offset] || _tiff.Values(picture, StripByteCounts) is not [var length])
            throw new UnsupportedFormatException("Sony raw samples in several strips are not read.");
        if (offset >= (ulong)_source.Length || length > (ulong)_source.Length)
        {
            throw new MalformedFileException(
                $"The Sony raw samples, {length} bytes at {offset}, are not in the file of {_source.Length} bytes."
            );
        }

        Stream = new RawStream((long)offset, (long)length, HighDepth);
    }

    private void ReadTiles(TiffIfd picture, long bits)
    {
        const ushort TileWidth = 322;
        const ushort TileLength = 323;
        const ushort TileOffsets = 324;
        const ushort TileByteCounts = 325;
        const int CellSide = 2;
        long width = Number(picture, TileWidth);
        long height = Number(picture, TileLength);
        if (bits is < LowDepth or > HighDepth)
            throw new UnsupportedFormatException($"Lossless Sony raw samples of {bits} bits are not read.");
        if (width is 0 or > ushort.MaxValue || height is 0 or > ushort.MaxValue || (width | height) % CellSide != 0)
            throw new UnsupportedFormatException($"A lossless Sony raw picture in tiles of {width}x{height} is not read.");

        long[] offsets = Array.ConvertAll(_tiff.Values(picture, TileOffsets), Place);
        long[] lengths = Array.ConvertAll(_tiff.Values(picture, TileByteCounts), Place);
        long tiles = ((Width + width - 1) / width) * ((Height + height - 1) / height);
        if (offsets.Length < tiles || lengths.Length < tiles)
        {
            throw new MalformedFileException(
                $"The Sony raw picture has {offsets.Length} tiles and {lengths.Length} lengths; its size needs {tiles}."
            );
        }

        offsets = offsets[..(int)tiles];
        lengths = lengths[..(int)tiles];
        long stored = 0;
        for (int i = 0; i < offsets.Length; i++)
            stored += Math.Min(lengths[i], Math.Max(_source.Length - offsets[i], 0));
        // Tiles that share their bytes would have a small file read again and again.
        if (stored > _source.Length)
        {
            throw new MalformedFileException(
                $"The Sony raw picture's tiles hold {stored} bytes, more than the file's {_source.Length}."
            );
        }

        if (stored * 8 < (long)Width * Height)
        {
            throw new MalformedFileException(
                $"The {Width}x{Height} Sony raw picture has {stored} bytes in its tiles, less than a bit a sample."
            );
        }

        (Form, Bits) = (SonyForm.Tiles, (int)bits);
        _tileBytes = stored;
        Tiles = new SonyTiles((int)width, (int)height, offsets, lengths);

        long Place(ulong value) => (long)Math.Min(value, (ulong)_source.Length);
    }

    private long Number(TiffIfd picture, ushort tag) =>
        _tiff.Values(picture, tag) is [var value, ..] ? (long)Math.Min(value, long.MaxValue) : 0;

    private RawMosaic ReadPattern(TiffIfd picture)
    {
        const ushort FilterPattern = 33422;
        ulong[] colors = _tiff.Values(picture, FilterPattern);
        if (colors.Length == 0)
            return Mosaic;

        byte[] pattern = Array.ConvertAll(colors, color => (byte)Math.Min(color, byte.MaxValue));
        return new RawMosaic(2, 2, pattern) is { IsBayer: true } mosaic
            ? mosaic
            : throw new UnsupportedFormatException($"A Sony sensor with the colours {string.Join(", ", colors)} is not read.");
    }

    // The part the camera's own pictures show, which newer files state.
    private RectI ReadCrop()
    {
        const ushort CropOrigin = 0x74C7;
        const ushort CropSize = 0x74C8;
        var whole = new RectI(0, 0, ActiveArea.Width, ActiveArea.Height);
        if (
            Picture is null
            || _tiff.Values(Picture, CropOrigin) is not [<= ushort.MaxValue and var x, <= ushort.MaxValue and var y]
            || _tiff.Values(Picture, CropSize) is not [<= ushort.MaxValue and var width, <= ushort.MaxValue and var height]
        )
        {
            return whole;
        }

        RectI crop = RectI.Intersect(new RectI((int)x, (int)y, (int)width, (int)height), whole);
        return crop.IsEmpty ? whole : crop;
    }
}
