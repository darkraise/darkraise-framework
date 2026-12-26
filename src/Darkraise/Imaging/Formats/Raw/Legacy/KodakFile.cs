// Origin: https://dechifro.org/dcraw/dcraw.c (parse_tiff_ifd, apply_tiff, identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Legacy;

/// <summary>How a Kodak camera stored its samples.</summary>
internal enum KodakForm
{
    /// <summary>12 bits a sample without gaps: the EasyShare cameras.</summary>
    Packed,

    /// <summary>The turned bytes of <see cref="KodakDc120Decoder"/>.</summary>
    Dc120,

    /// <summary>Kodak's own compression.</summary>
    Kodak65000,

    /// <summary>One lossless JPEG stream: the DCS cameras on a Canon body.</summary>
    LosslessJpeg,
}

/// <summary>What a Kodak file says of its picture and where the samples are.</summary>
/// <param name="Picture">The size and the facts.</param>
/// <param name="Form">How the samples are stored.</param>
/// <param name="Stream">Where they are.</param>
/// <param name="Table">What a stored sample stands for, or null when it is the sample itself. The decoder applies it.</param>
/// <param name="LittleEndian">The file's byte order.</param>
internal sealed record KodakFile(VendorPicture Picture, KodakForm Form, RawStream Stream, ushort[]? Table, bool LittleEndian)
{
    private const string Dc120 = "DC120";

    // The directory of an EasyShare's sensor states no size and no strip, but numbers among which are two parts of the
    // samples' place.
    private const ushort EasyShareData = 64772;

    /// <exception cref="MalformedFileException">The file has no raw picture, or states a part of it only.</exception>
    /// <exception cref="UnsupportedFormatException">Its sensor or compression is one that is not read.</exception>
    public static KodakFile Read(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        KodakDirectory? kodak = KodakDirectory.Find(tiff);
        if (FindEasyShare(tiff) is { } sensor)
            return ReadEasyShare(tiff, sensor, kodak);

        TiffIfd raw = tiff.Picture ?? throw new MalformedFileException("The Kodak file has no raw picture.");
        if (ModelOf(tiff) == Dc120)
            return ReadDc120(tiff, raw, kodak);

        const ushort Photometric = 262;
        const int ColorFilterArray = 32803;
        const int LosslessJpeg = 7;
        KodakForm form = tiff.Value(raw, 259) switch
        {
            LosslessJpeg => KodakForm.LosslessJpeg,
            Kodak65000Decoder.Compression when tiff.Value(raw, Photometric) == ColorFilterArray => KodakForm.Kodak65000,
            Kodak65000Decoder.Compression => throw new UnsupportedFormatException(
                "Kodak's compression 65000 of RGB or YCbCr samples is not supported, only that of a mosaic."
            ),
            var other => throw new UnsupportedFormatException(
                $"Kodak raw samples of TIFF compression {other} are not supported."
            ),
        };
        var stream = new RawStream(tiff.Value(raw, 273), tiff.Value(raw, 279), tiff.Bits(raw, 258));
        return Create(tiff, raw, kodak, form, stream, (tiff.Side(raw, 256), tiff.Side(raw, 257)));
    }

    /// <summary>The camera's colour facts.</summary>
    public static RawCameraColor Color(VendorTiff tiff, KodakDirectory? kodak)
    {
        string model = ModelOf(tiff);
        double[] gains = kodak?.Gains() ?? [];
        RawCameraColor color = VendorFacts.Color(tiff.Make, model, gains);
        return model == Dc120 && CameraToRgb(tiff) is { } matrix ? color with { RgbCam = matrix } : color;
    }

    private static KodakFile Create(
        VendorTiff tiff,
        TiffIfd raw,
        KodakDirectory? kodak,
        KodakForm form,
        RawStream stream,
        (int Width, int Height) size
    )
    {
        const ushort Linearization = 291;
        string model = ModelOf(tiff);
        ushort[]? table = form is KodakForm.Kodak65000 or KodakForm.LosslessJpeg
            ? kodak?.LinearTable() ?? KodakDirectory.LinearTable(tiff, raw, Linearization)
            : null;

        // The only one of the monochrome sensors with a black level of its own.
        int[] black = model == "DCS660M" ? [214] : [];
        var levels = new FileLevels
        {
            Bits = stream.Bits,
            Black = black,
            BlackColumns = black.Length == 0 ? 2 : 1,
            BlackRows = black.Length == 0 ? 2 : 1,
            White = table is null ? 0 : table[^1],
        };
        (RectI area, RectI crop) = VendorPicture.Place(
            size.Width,
            size.Height,
            new RectI(0, 0, size.Width, size.Height),
            kodak?.Crop
        );
        var facts = new RawFrameFacts
        {
            Mosaic = Mosaic(tiff, raw, model),
            ActiveArea = area,
            Crop = crop,
            Levels = VendorFacts.Levels(tiff.Make, model, levels),
            Color = Color(tiff, kodak),
            Orientation = tiff.Orientation,
        };
        return new KodakFile(new VendorPicture(size.Width, size.Height, facts), form, stream, table, tiff.Reader.LittleEndian);
    }

    private static TiffIfd? FindEasyShare(VendorTiff tiff)
    {
        const int LeastNumbers = 13;
        foreach (TiffIfd directory in tiff.Directories)
        {
            if (directory.Find(EasyShareData) is { Count: >= LeastNumbers })
                return directory;
        }

        return null;
    }

    private static KodakFile ReadEasyShare(VendorTiff tiff, TiffIfd sensor, KodakDirectory? kodak)
    {
        const int Bits = 12;
        ulong[] numbers = tiff.Values(sensor, EasyShareData);
        if (kodak?.Size is not (> 0 and var width, > 0 and var height) || numbers.Length == 0)
            throw new MalformedFileException("The Kodak file does not state the size and the place of its raw picture.");

        // dcraw's places: the P-series states its own, and the later cameras have one of two.
        const int FirstPlace = 0x15000;
        const int SecondPlace = 0x17000;
        long offset = (long)Math.Min(numbers[4], uint.MaxValue) + (long)Math.Min(numbers[12], uint.MaxValue);
        if (tiff.Model.StartsWith("EasyShare", StringComparison.OrdinalIgnoreCase))
            offset = offset < FirstPlace ? FirstPlace : SecondPlace;

        return Create(tiff, sensor, kodak, KodakForm.Packed, new RawStream(offset, long.MaxValue, Bits), (width, height));
    }

    private static KodakFile ReadDc120(VendorTiff tiff, TiffIfd raw, KodakDirectory? kodak)
    {
        const int Bits = 8;
        if (tiff.Value(raw, 259) is not 1 and var compression)
            throw new UnsupportedFormatException($"A DC120's raw samples of TIFF compression {compression} are not supported.");

        var stream = new RawStream(tiff.Value(raw, 273), tiff.Value(raw, 279), Bits);
        return Create(tiff, raw, kodak, KodakForm.Dc120, stream, (KodakDc120Decoder.Width, KodakDc120Decoder.Height));
    }

    private static string ModelOf(VendorTiff tiff) => tiff.Model.Contains(Dc120, StringComparison.Ordinal) ? Dc120 : tiff.Model;

    private static RawMosaic? Mosaic(VendorTiff tiff, TiffIfd raw, string model)
    {
        const ushort Pattern = 33422;
        const ushort EasySharePattern = 64777;
        if (model is "DCS660M" or "DCS760M")
            return null;

        ulong[] stated = tiff.Values(raw, Pattern);
        if (stated.Length == 0)
            stated = tiff.Values(raw, EasySharePattern);
        byte[] colors = Array.ConvertAll(stated, color => (byte)Math.Min(color, byte.MaxValue));

        // The DCS620X and DCS720X see cyan, magenta and yellow.
        if (model is "DCS620X" or "DCS720X" || (colors.Length != 0 && BayerPlaces.Find(colors) is null))
            throw new UnsupportedFormatException($"The Kodak {model} has a sensor of other colours than red, green and blue.");
        return BayerPlaces.Find(colors) ?? BayerPlaces.Grbg;
    }

    // Three rows of an offset and three factors, to the picture's own red, green and blue.
    private static float[]? CameraToRgb(VendorTiff tiff)
    {
        const ushort Matrix = 37400;
        const int Numbers = 12;
        foreach (TiffIfd directory in tiff.Directories)
        {
            if (directory.Find(Matrix) is not { Count: Numbers } entry)
                continue;

            try
            {
                double[] stated = tiff.Reader.ReadDoubles(entry);
                float[] matrix = new float[Numbers];
                for (int row = 0; row < Numbers; row += 4)
                {
                    for (int column = 0; column < 3; column++)
                        matrix[row + column] = (float)stated[row + 1 + column];
                }

                if (Array.TrueForAll(matrix, float.IsFinite))
                    return matrix;
            }
            catch (MalformedFileException)
            {
                // As good as absent.
            }
        }

        return null;
    }
}
