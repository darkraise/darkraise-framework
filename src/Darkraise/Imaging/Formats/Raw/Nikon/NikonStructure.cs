// Origin: https://dechifro.org/dcraw/dcraw.c (apply_tiff, identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Nikon;

/// <summary>How a NEF or NRW file stores its picture. Reading it allocates nothing of the picture's size.</summary>
internal sealed class NikonStructure
{
    private const int LowDepth = 12;
    private const int HighDepth = 14;

    private readonly IByteSource _source;
    private readonly VendorTiff _tiff;
    private readonly TiffIfd _picture;

    private NikonStructure(IByteSource source, VendorTiff tiff, TiffIfd picture, RawDecodeContext context)
    {
        const ushort BitsPerSample = 258;
        const ushort Compression = 259;
        const ushort SamplesPerPixel = 277;
        _source = source;
        _tiff = tiff;
        _picture = picture;
        Note = tiff.OpenMakerNote();
        Width = tiff.Side(picture, 256);
        Height = tiff.Side(picture, 257);
        context.Limits.CheckImage(Width, Height);
        if (Number(SamplesPerPixel) is > 1 and var samples)
            throw new UnsupportedFormatException($"A Nikon raw picture of {samples} samples a pixel (NEFX) is not read.");

        Bits = (int)Math.Min(Number(BitsPerSample), int.MaxValue);
        bool isOneStrip = ReadStrips();
        int spareColumns = 0;
        switch (Number(Compression))
        {
            case 0 or 1:
                Packed = Uncompressed();
                RequireHalf(Packed);
                break;
            case 34713:
                Packed = ReadForm(isOneStrip, out spareColumns);
                if (Packed is not null)
                    RequireHalf(Packed);
                break;
            case var other:
                throw new UnsupportedFormatException($"Nikon raw samples of TIFF compression {other} are not read.");
        }

        ActiveArea = Channels == 1 ? NikonArea.Read(tiff.Model, Width, Height, spareColumns) : new RectI(0, 0, Width, Height);
        Crop = ReadCrop();
        Mosaic = Channels == 1 ? ReadPattern() : null;
    }

    /// <summary>The columns stored, those that hold nothing of the picture included.</summary>
    public int Width { get; private set; }

    public int Height { get; }

    /// <summary>1, or 3 for the small raw, whose colours the camera has balanced and developed.</summary>
    public int Channels { get; private set; } = 1;

    /// <summary>The bits of a stored sample.</summary>
    public int Bits { get; private set; }

    /// <summary>The samples; inside the file unless they are uncompressed.</summary>
    public RawStream Stream { get; private set; }

    /// <summary>How the samples lie; null when they are compressed and for the small raw.</summary>
    public PackedLayout? Packed { get; }

    public MakerNote? Note { get; }

    public RawMosaic? Mosaic { get; }

    public RectI ActiveArea { get; }

    public RectI Crop { get; }

    private bool IsCoolpix => _tiff.Model.StartsWith("COOLPIX", StringComparison.Ordinal);

    // The P330, P340, P7700 and P7800, whose sensor has 4,032 columns, store and state their samples as other cameras do.
    private bool IsCoolpixP => _tiff.Model.StartsWith("COOLPIX P", StringComparison.Ordinal) && Width != 4032;

    // 12 bits in the high ones of a word, and the levels those of the whole word.
    private bool HasLevelsOfWholeWords => LaterFacts.NikonWordWhite(_tiff.Model) != 0;

    private bool HasUnitsOfFour => IsCoolpixP || _tiff.Model.StartsWith("COOLPIX B", StringComparison.Ordinal);

    /// <exception cref="UnsupportedFormatException">The picture is stored in a form that is not read; the message names it.</exception>
    /// <exception cref="MalformedFileException">The file contradicts itself.</exception>
    /// <exception cref="ImageLimitExceededException">The picture passes a limit.</exception>
    public static NikonStructure Read(IByteSource source, VendorTiff tiff, RawDecodeContext context) =>
        new(source, tiff, tiff.Picture ?? throw new UnsupportedFormatException("The Nikon file has no raw picture."), context);

    private long Number(ushort tag) => _tiff.Values(_picture, tag) is [var value, ..] ? (long)Math.Min(value, long.MaxValue) : 0;

    // Several strips are read as one, for which they must follow each other. False when there are several.
    private bool ReadStrips()
    {
        const ushort StripOffsets = 273;
        const ushort StripByteCounts = 279;
        ulong[] offsets = _tiff.Values(_picture, StripOffsets);
        ulong[] counts = _tiff.Values(_picture, StripByteCounts);
        if (offsets.Length == 0 || offsets.Length != counts.Length)
            throw new MalformedFileException($"The Nikon raw picture has {offsets.Length} strips and {counts.Length} lengths.");

        ulong end = offsets[0];
        for (int i = 0; i < offsets.Length; i++)
        {
            if (offsets[i] != end)
                throw new UnsupportedFormatException("Nikon raw strips that do not follow each other in the file are not read.");
            if (counts[i] > (ulong)_source.Length || end >= (ulong)_source.Length)
            {
                throw new MalformedFileException(
                    $"The Nikon raw samples, {counts[i]} bytes at {end}, are not in the file of {_source.Length} bytes."
                );
            }

            end += counts[i];
        }

        Stream = new RawStream((long)offsets[0], (long)(end - offsets[0]), Bits);
        return offsets.Length == 1;
    }

    // Uncompressed samples may end early, as some cameras' files do.
    private void RequireWhole()
    {
        if (Stream.Length > _source.Length - Stream.Offset)
        {
            throw new MalformedFileException(
                $"The Nikon raw samples, {Stream.Length} bytes at {Stream.Offset}, end past the file's {_source.Length} bytes."
            );
        }
    }

    // PackedSamples takes a file with half of its rows; one with fewer is refused before its frame is rented.
    private void RequireHalf(PackedLayout layout)
    {
        long rows = (_source.Length - layout.Offset) / layout.RowBytes + 1;
        if (rows * 2 < Height)
        {
            throw new MalformedFileException(
                $"The Nikon file has {_source.Length - layout.Offset} bytes for {Height} rows of {layout.RowBytes}."
            );
        }
    }

    private PackedLayout Uncompressed()
    {
        string model = _tiff.Model;
        long pixels = (long)Width * Height;
        switch (Bits)
        {
            case LowDepth:
                long rowBytes = RowBytes(LowDepth);

                // The first COOLPIX cameras with raw files store the even rows before the odd ones.
                if (model.StartsWith('E'))
                    return Layout(rowBytes, 1) with { OddRowsOffset = Stream.Offset + (Height + 1) / 2 * rowBytes };

                if (Stream.Length == pixels * 2)
                    return Words();
                if (HasUnitsOfFour)
                    return Layout(rowBytes, 4);

                bool isSwapped = model == "D4S" || model.StartsWith("D810", StringComparison.Ordinal);
                return isSwapped && Stream.Length * 2 == pixels * 3 ? Layout(rowBytes, 3, 1) : Layout(rowBytes, 1);
            case HighDepth when Stream.Length * 4 == pixels * 7:
                return Layout(RowBytes(HighDepth), 1);
            case HighDepth or 16:
                return Words();
            default:
                throw new UnsupportedFormatException($"Uncompressed Nikon raw samples of {Bits} bits are not read.");
        }

        PackedLayout Words() => Layout(2L * Width, 1) with { IsWords = true, BigEndianWords = !_tiff.Reader.LittleEndian };
    }

    // One number names every form but the plainest; the bytes of a row tell them apart. Null when the samples need a decoder.
    private PackedLayout? ReadForm(bool isOneStrip, out int spareColumns)
    {
        long pixels = (long)Width * Height;
        long bytes = Stream.Length;
        long groupedRow = (Width + 9L) / 10 * 16;
        spareColumns = 0;
        if (groupedRow * Height == bytes)
        {
            // The D100 stores six columns more than its file states; the last three are empty.
            if (_tiff.Model == "D100")
            {
                Width += 6;
                spareColumns = 3;
            }

            return Low(Layout(groupedRow, 1)) with
            {
                ByteAfterTenSamples = true,
            };
        }

        if (pixels * 3 == bytes * 2)
        {
            if (HasUnitsOfFour || !isOneStrip)
                return Low(Layout(RowBytes(LowDepth), 4));
            return Low(IsCoolpix ? Layout(RowBytes(LowDepth), 1) : Layout(RowBytes(LowDepth), 3, 1));
        }

        if (pixels * 3 == bytes)
        {
            RequireWhole();
            Channels = 3;
            Bits = LowDepth;
            Stream = Stream with { Bits = LowDepth };
            return null;
        }

        // Words with the sample in their high bits.
        if (pixels * 2 == bytes)
        {
            PackedLayout words = Layout(2L * Width, 1) with { IsWords = true, BigEndianWords = true };
            if (!HasLevelsOfWholeWords)
                return Low(words) with { WordShift = 4 };
            Bits = 16;
            return words with { BitsPerSample = 16 };
        }

        if (Padded(LowDepth) * Height == bytes)
            return Low(Layout(Padded(LowDepth), 3, 1)) with { UnitsStartAtRow = true };
        if (Padded(HighDepth) * Height == bytes)
        {
            Bits = HighDepth;
            return Layout(Padded(HighDepth), 7, 3) with { UnitsStartAtRow = true };
        }

        if (Padded(3 * LowDepth) * Height == bytes || Padded(3 * HighDepth) * Height == bytes)
            throw new UnsupportedFormatException("A Nikon raw picture of three colours a pixel (NEFX) is not read.");

        CheckCompressed(isOneStrip);
        return null;

        long Padded(int bits) => ((long)Width * bits / 8 + 15) / 16 * 16;
    }

    private void CheckCompressed(bool isOneStrip)
    {
        // JPEG XS: its start and its capabilities.
        ReadOnlySpan<byte> highEfficiency = [0xFF, 0x10, 0xFF, 0x50];
        Span<byte> start = stackalloc byte[highEfficiency.Length];
        if (_source.ReadAt(Stream.Offset, start) == start.Length && start.SequenceEqual(highEfficiency))
            throw new UnsupportedFormatException("Nikon High Efficiency raw files (HE and HE*) are not read.");
        if (Bits is not (LowDepth or HighDepth))
            throw new UnsupportedFormatException($"Compressed Nikon raw samples of {Bits} bits are not read.");
        if (!isOneStrip)
            throw new UnsupportedFormatException("Compressed Nikon raw samples in several strips are not read.");
        RequireWhole();
        if (Stream.Length * 8 < (long)Width * Height)
        {
            throw new MalformedFileException(
                $"The {Width}x{Height} Nikon raw picture has {Stream.Length} bytes, less than a bit a sample."
            );
        }
    }

    private long RowBytes(int bits) => ((long)Width * bits + 7) / 8;

    private PackedLayout Layout(long rowBytes, int unitBytes, int columnSwap = 0) =>
        new(Stream.Offset, rowBytes, Bits, unitBytes) { ColumnSwap = columnSwap };

    private PackedLayout Low(PackedLayout layout)
    {
        Bits = LowDepth;
        return layout with { BitsPerSample = LowDepth };
    }

    // The part the camera's own pictures show, counted from the corner of the stored picture.
    private RectI ReadCrop()
    {
        const ushort CropArea = 0x45;
        var whole = new RectI(0, 0, ActiveArea.Width, ActiveArea.Height);
        if (
            Note?.Integers(CropArea) is not [var x, var y, var width, var height] stated
            || stated.AsSpan().ContainsAnyExceptInRange(0, ushort.MaxValue)
        )
        {
            return whole;
        }

        var crop = new RectI((int)x - ActiveArea.X, (int)y - ActiveArea.Y, (int)width, (int)height);
        crop = RectI.Intersect(crop, whole);
        return crop.IsEmpty ? whole : crop;
    }

    // It counts from the corner of the lit part, except in the D200's files, which count from the stored picture's.
    private RawMosaic ReadPattern()
    {
        const ushort FilterPattern = 33422;
        ulong[] colors = _tiff.Values(_picture, FilterPattern);
        if (colors.Length == 0 || _tiff.Model == "D200" || IsCoolpixP)
            colors = [0, 1, 1, 2];

        byte[] pattern = Array.ConvertAll(colors, color => (byte)Math.Min(color, byte.MaxValue));
        return new RawMosaic(2, 2, pattern) is { IsBayer: true } mosaic
            ? mosaic
            : throw new UnsupportedFormatException($"A Nikon sensor with the colours {string.Join(", ", colors)} is not read.");
    }
}
