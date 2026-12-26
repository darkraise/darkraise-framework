// Origin: https://dechifro.org/dcraw/dcraw.c (identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>What the directories of a Hasselblad 3FR or FFF file say of its raw picture, checked.</summary>
internal sealed class HasselbladFile
{
    private const int LosslessJpeg = 7;
    private const int Uncompressed = 1;

    // The H4D-60's 3FR files: their samples are stored above a level that no tag states.
    private const int H4D60Width = 9044;
    private const int H4D60Level = 256;

    private readonly VendorTiff _tiff;

    private HasselbladFile(VendorTiff tiff, TiffIfd raw)
    {
        _tiff = tiff;
        Width = Side(raw, 256);
        Height = Side(raw, 257);
        IsCompressed = Number(raw, 259, Uncompressed) == LosslessJpeg;
        Shots = (int)Math.Min(Number(raw, 277, 1), int.MaxValue);
        Offset = (long)Math.Min(Number(raw, 273, 0), long.MaxValue);
        Length = (long)Math.Min(Number(raw, 279, 0), long.MaxValue);
        LittleEndian = tiff.Reader.LittleEndian;
        StartLevel = Width == H4D60Width ? H4D60Level : 0;
    }

    /// <summary>The stored columns.</summary>
    public int Width { get; }

    /// <summary>The stored rows.</summary>
    public int Height { get; }

    /// <summary>Whether the samples are Hasselblad's form of lossless JPEG and not words.</summary>
    public bool IsCompressed { get; }

    /// <summary>The pictures that a compressed file holds sample by sample; the first is read.</summary>
    public int Shots { get; }

    /// <summary>The first byte of the samples.</summary>
    public long Offset { get; }

    /// <summary>The bytes of the samples that the file holds.</summary>
    public long Length { get; private set; }

    /// <summary>The byte order of uncompressed words.</summary>
    public bool LittleEndian { get; }

    /// <summary>What the first prediction of a row lies above the middle of 16 bits.</summary>
    public int StartLevel { get; }

    /// <summary>The camera's facts.</summary>
    public RawFrameFacts Facts { get; private set; } = null!;

    /// <summary>Reads the directories and checks the picture's size against the limits.</summary>
    /// <exception cref="UnsupportedFormatException">The samples are stored in another way.</exception>
    /// <exception cref="MalformedFileException">The file is damaged or has too few bytes for its samples.</exception>
    /// <exception cref="ImageLimitExceededException">The picture passes a limit.</exception>
    public static HasselbladFile Read(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        TiffIfd raw = tiff.Picture ?? throw new MalformedFileException("The Hasselblad file has no raw picture.");
        var file = new HasselbladFile(tiff, raw);
        file.Check(raw, source, context.Limits);
        file.Facts = file.ReadFacts(raw, source, context);
        return file;
    }

    /// <summary>The camera's colour facts.</summary>
    public static RawCameraColor ReadColor(VendorTiff tiff, IByteSource source, RawDecodeContext context)
    {
        const ushort AsShotNeutral = 50728;
        double[] gains = [.. ReadDoubles(tiff, AsShotNeutral, 3).Select(neutral => 1 / neutral)];
        return VendorFacts.Color(tiff.Make, tiff.Model, gains, ReadMatrix(tiff, source, context));
    }

    /// <summary>The previews of the file's directories.</summary>
    public static IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context) =>
        RgbPreviews.Read(VendorTiff.Open(source, 0, context), source.Length);

    private void Check(TiffIfd raw, IByteSource source, DecodeLimits limits)
    {
        ulong form = Number(raw, 259, Uncompressed);
        ulong bits = Number(raw, 258, 0);
        if (form is not (Uncompressed or LosslessJpeg) || bits != 16)
        {
            throw new UnsupportedFormatException(
                $"Hasselblad raw samples of {bits} bits and TIFF compression {form} are not supported."
            );
        }

        if (Shots < 1 || Shots > (IsCompressed ? HasselbladDecoder.MaxShots : 1))
            throw new UnsupportedFormatException($"A Hasselblad file of {Shots} shots is not supported.");

        limits.CheckImage(Width, Height);
        if (IsCompressed && Width % 2 != 0)
            throw new MalformedFileException($"The Hasselblad file's rows have {Width} samples, which are no pairs.");

        // Its files state the bytes of uncompressed samples, more than there are, for compressed ones.
        Length = Math.Min(Length, Math.Max(0, source.Length - Offset));
        long leastBits = (long)Width * Height * Shots * (IsCompressed ? 1 : 16);
        if (Length * 8 < leastBits)
        {
            throw new MalformedFileException($"The Hasselblad file has {Length} bytes for its {Width}x{Height} samples.");
        }
    }

    private RawFrameFacts ReadFacts(TiffIfd raw, IByteSource source, RawDecodeContext context)
    {
        const ushort BlackLevel = 50714;
        const ushort WhiteLevel = 50717;
        const ushort CropOrigin = 50719;
        const ushort CropSize = 50720;
        const int H4D60White = 0x8101;
        RectI frame = new(0, 0, Width, Height);

        // The crop of these files counts from the frame's corner, unlike a DNG's.
        RectI crop =
            Pair(raw, CropOrigin) is { } origin && Pair(raw, CropSize) is { } size
                ? RectI.Intersect(frame, new RectI(origin.X, origin.Y, size.X, size.Y))
                : default;
        RectI area = RectI.Intersect(frame, LitArea(crop.IsEmpty ? frame : crop));
        if (area.IsEmpty)
            throw new MalformedFileException(
                $"The Hasselblad file's {Width}x{Height} samples hold nothing of its sensor's picture."
            );

        crop = RectI.Intersect(crop, area);
        double[] black = ReadDoubles(raw, BlackLevel, 1);

        // The samples of several shots lose their lowest bit, and the stated black with them.
        int stated = (black is [>= 0 and <= ushort.MaxValue] ? (int)black[0] : 0) >> (Shots > 1 ? 1 : 0);
        int level = StartLevel + stated;
        (string make, string model) = (_tiff.Make, _tiff.Model);
        var levels = new FileLevels
        {
            Bits = 16,
            Black = [level, level, level, level],
            White = StartLevel != 0 ? H4D60White : (int)Math.Min(Number(raw, WhiteLevel, 0), ushort.MaxValue),
        };

        // Every sensor starts with a red sample, its masked border counted, and green follows in the row and the column.
        int phase = (area.Y & 1) * 2 + (area.X & 1);
        byte[] colors = phase switch
        {
            0 => [0, 1, 1, 2],
            1 => [1, 0, 2, 1],
            2 => [1, 2, 0, 1],
            _ => [2, 1, 1, 0],
        };
        return new RawFrameFacts
        {
            Mosaic = new RawMosaic(2, 2, colors),
            ActiveArea = area,
            Crop = crop.IsEmpty
                ? new RectI(0, 0, area.Width, area.Height)
                : new RectI(crop.X - area.X, crop.Y - area.Y, crop.Width, crop.Height),
            Levels = VendorFacts.Levels(make, model, levels),
            Color = ReadColor(_tiff, source, context),
            Orientation = _tiff.Orientation,
        };
    }

    // Each sensor is known by its columns; of another one the part that the file shows counts as lit. A first column that is
    // odd gives way to the next, so that the picture starts with a whole cell of the pattern.
    private RectI LitArea(RectI shown)
    {
        RectI lit =
            LaterFacts.LitPart("Hasselblad", _tiff.Model, Width, Height)
            ?? Width switch
            {
                4090 => new RectI(3, 6, Width - 10, Height - 6),
                7262 => new RectI(7, 4, 7248, 5444),
                7410 or 8282 => new RectI(41, 4, Width - 82, Height - 84),
                8384 => new RectI(46, 96, 8280, 6208),
                H4D60Width => new RectI(40, 8, 8964, 6716),
                _ => default,
            };
        if (lit.IsEmpty)
            return shown;

        int odd = lit.X & 1;
        return new RectI(lit.X + odd, lit.Y, lit.Width - odd, lit.Height);
    }

    // The one matrix is in the first directory of a 3FR; an FFF holds that directory as a TIFF of its own in an entry.
    private static double[] ReadMatrix(VendorTiff tiff, IByteSource source, RawDecodeContext context)
    {
        const ushort ColorMatrix = 50721;
        const ushort CameraFile = 50459;
        double[] matrix = ReadDoubles(tiff, ColorMatrix, 9);
        if (matrix.Length != 0)
            return matrix;

        foreach (TiffIfd directory in tiff.Directories)
        {
            if (directory.Find(CameraFile) is not { IsInline: false } entry || entry.ValueOrOffset >= (ulong)source.Length)
                continue;

            try
            {
                return ReadDoubles(VendorTiff.Open(source, (long)entry.ValueOrOffset, context), ColorMatrix, 9);
            }
            catch (MalformedFileException)
            {
                return [];
            }
        }

        return [];
    }

    private static double[] ReadDoubles(VendorTiff tiff, ushort tag, int count)
    {
        foreach (TiffIfd directory in tiff.Directories)
        {
            if (ReadDoubles(tiff, directory, tag, count) is { Length: not 0 } values)
                return values;
        }

        return [];
    }

    private double[] ReadDoubles(TiffIfd directory, ushort tag, int count) => ReadDoubles(_tiff, directory, tag, count);

    // Empty when the entry is missing, damaged, or not of so many numbers.
    private static double[] ReadDoubles(VendorTiff tiff, TiffIfd directory, ushort tag, int count)
    {
        if (directory.Find(tag) is not { } entry || entry.Count != (ulong)count)
            return [];

        try
        {
            return tiff.Reader.ReadDoubles(entry);
        }
        catch (MalformedFileException)
        {
            return [];
        }
    }

    private (int X, int Y)? Pair(TiffIfd directory, ushort tag) =>
        _tiff.Values(directory, tag) is [<= ushort.MaxValue and var x, <= ushort.MaxValue and var y] ? ((int)x, (int)y) : null;

    private int Side(TiffIfd directory, ushort tag) => (int)Math.Min(Number(directory, tag, 0), int.MaxValue);

    private ulong Number(TiffIfd directory, ushort tag, ulong missing) =>
        _tiff.Values(directory, tag) is [var value, ..] ? value : missing;
}
