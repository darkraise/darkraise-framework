// Origin: https://dechifro.org/dcraw/dcraw.c (apply_tiff, identify, parse_makernote)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Olympus;

/// <summary>Reads the ORF files of Olympus and OM System.</summary>
internal sealed class OlympusOrfReader : IRawFormatReader
{
    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.OlympusOrf];

    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        return Color(tiff, new OlympusNote(tiff.OpenMakerNote()));
    }

    public SizeI ReadSize(IByteSource source, RawDecodeContext context) =>
        Read(source, context, out _, out _, out _).Size(context.Limits);

    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        VendorPicture picture = Read(source, context, out VendorTiff tiff, out OlympusForm form, out OlympusNote note);
        if (form.Packed is { } layout)
            return picture.Decode(source, layout, context);

        TiffIfd raw = tiff.Picture!;
        var stream = new RawStream(tiff.Value(raw, 273), tiff.Value(raw, 279), form.Bits);

        // Three bits, a code and two low bits at least.
        const int LeastBits = 6;
        return picture.Decode(
            source,
            stream,
            LeastBits,
            context,
            frame =>
            {
                if (form.Bits <= 12)
                    OlympusDecoder.Decode(source, stream, frame, context);
                else if (note.ImageProcessing is { } steering)
                    LaterDecoders.Olympus14(source, stream, steering, frame, context);
                else
                    throw new MalformedFileException("The 14-bit Olympus file has no image processing directory.");
            }
        );
    }

    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        var previews = new List<RawPreview>(tiff.Previews());
        foreach ((long offset, long length) in new OlympusNote(tiff.OpenMakerNote()).Previews())
        {
            if (
                !previews.Exists(other => other.Offset == offset)
                && VendorPreviews.Find(source, offset, (ulong)length, tiff.Orientation) is { } preview
            )
            {
                previews.Add(preview);
            }
        }

        return previews;
    }

    // The later cameras' files, and the profiles made for them, name the maker's successor; the table does not.
    private static RawCameraColor Color(VendorTiff tiff, OlympusNote note)
    {
        RawCameraColor color = VendorFacts.Color(tiff.Make, tiff.Model, note.Gains());
        string stated = tiff.StatedMake;
        return stated.StartsWith("OM Digital", StringComparison.OrdinalIgnoreCase) ? color with { Make = stated } : color;
    }

    /// <summary>The facts of the picture, with what a decode of it needs.</summary>
    public static VendorPicture Read(
        IByteSource source,
        RawDecodeContext context,
        out VendorTiff tiff,
        out OlympusForm form,
        out OlympusNote note
    )
    {
        tiff = VendorTiff.Open(source, 0, context);
        TiffIfd raw = tiff.Picture ?? throw new MalformedFileException("The Olympus file has no raw picture.");
        note = new OlympusNote(tiff.OpenMakerNote());
        int width = tiff.Side(raw, 256);

        // The C-5060's directory leaves out the last row of an even number.
        int height = tiff.Side(raw, 257);
        height += height & 1;

        form = OlympusForm.Find(tiff, raw, width, height, note.ValidBits);
        RawMosaic mosaic = Mosaic(tiff);
        (RectI area, RectI shown) = VendorPicture.Place(width, height, LitPart(tiff.Model, width, height), note.Crop());
        var facts = new RawFrameFacts
        {
            Mosaic = mosaic,
            ActiveArea = area,
            Crop = shown,
            Levels = VendorFacts.Levels(tiff.Make, tiff.Model, Levels(tiff.Model, form, note, mosaic)),
            Color = Color(tiff, note),
            Orientation = tiff.Orientation,
        };
        return new VendorPicture(width, height, facts);
    }

    private static FileLevels Levels(string model, OlympusForm form, OlympusNote note, RawMosaic mosaic)
    {
        // Black is stated for 12 bits when a sample has 14.
        int scale = form.Bits > 12 ? 1 << (form.Bits - 12) : 1;
        long[] stated = note.Blacks();
        int[] black = stated is [var red, var greenOfRed, var greenOfBlue, var blue]
            ? BayerPlaces.Levels(mosaic, Level(red), Level(greenOfRed), Level(greenOfBlue), Level(blue))
            : [];

        // Three cameras of uncompressed words that end below their 12 bits; the first two state a black that is none.
        bool isWords = form.Packed is { IsWords: true };
        (int white, black) = model.ToUpperInvariant() switch
        {
            "E-300" or "E-500" when isWords => (0xFC3, []),
            "E-330" when isWords => (0xF79, black),
            _ => (0, black),
        };
        return new FileLevels
        {
            Bits = form.Bits,
            Black = black,
            White = white,

            // The table has the levels of these cameras for words read as 12 bits.
            DecodedWhite = form.Bits < 12 ? (1 << form.Bits) - 1 : 0,
        };

        int Level(long value) => (int)Math.Min(value, ushort.MaxValue) * scale;
    }

    private static RawMosaic Mosaic(VendorTiff tiff)
    {
        const ushort Pattern = 41730;
        const int HeaderBytes = 4;
        Span<byte> stored = stackalloc byte[HeaderBytes + 4];
        foreach (TiffIfd directory in tiff.Directories)
        {
            if (directory.Find(Pattern) is not { Count: 8 } entry)
                continue;

            try
            {
                tiff.Reader.ReadBytes(entry, stored);
                if (BayerPlaces.Find(stored[HeaderBytes..]) is { } mosaic)
                    return mosaic;
            }
            catch (MalformedFileException)
            {
                // As good as absent.
            }
        }

        return BayerPlaces.Rggb;
    }

    // Covered columns and rows lie at the right and the bottom.
    private static RectI LitPart(string model, int width, int height)
    {
        if (LaterFacts.LitPart("Olympus", model, width, height) is { } known)
            return known;

        (int columns, int rows) = width switch
        {
            4100 => (4, 0),
            4080 => (24, 0),
            9280 => (6, 6),
            _ => (0, 0),
        };
        columns += model.ToUpperInvariant() switch
        {
            "E-300" or "E-500" => 20,
            "E-330" => 30,
            "TG-4" => 16,
            "TG-5" => 6,
            "STYLUS1" or "STYLUS1,1S" => 16,
            _ => 0,
        };
        return new RectI(0, 0, width - columns, height - rows);
    }
}
