// Origin: https://dechifro.org/dcraw/dcraw.c (identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Sony;

/// <summary>
/// Reads Sony's ARW and SR2 files: uncompressed, both lossy compressions and the lossless one of full size. The lossless sizes
/// M and S, the lossy compression of 2025 and the SRF files are refused by name. Sony's cameras sold by Hasselblad write the
/// same files.
/// </summary>
internal sealed class SonyReader : IRawFormatReader
{
    private const string Make = "Sony";

    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.SonyArw];

    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        SonyStructure structure = SonyStructure.Read(source, tiff, context);
        return Color(tiff, ReadFacts(source, tiff, structure, context).Gains);
    }

    public SizeI ReadSize(IByteSource source, RawDecodeContext context)
    {
        RectI crop = SonyStructure.Read(source, VendorTiff.Open(source, 0, context), context).Crop;
        return new SizeI(crop.Width, crop.Height);
    }

    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        SonyStructure structure = SonyStructure.Read(source, tiff, context);
        structure.CheckBytes(context.Limits);
        SonyPrivate.Facts stated = ReadFacts(source, tiff, structure, context);
        var facts = new RawFrameFacts
        {
            Mosaic = structure.Mosaic,
            ActiveArea = structure.ActiveArea,
            Crop = structure.Crop,
            Levels = VendorFacts.Levels(Make, SonyStructure.CameraName(tiff), Levels(structure, stated.Black)),
            Color = Color(tiff, stated.Gains),
            Orientation = tiff.Orientation,
        };

        const ushort Curve = 0x7010;
        ushort[] curve = structure.Form == SonyForm.Blocks ? SonyDecoder.Curve(tiff.Values(structure.Picture!, Curve)) : [];
        RawFrame frame = RawFrame.Create(structure.Width, structure.Height, 1, false, facts, context.Limits);
        try
        {
            Decode(source, structure, curve, frame, context);
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context) =>
        VendorTiff.Open(source, 0, context).Previews();

    private static void Decode(
        IByteSource source,
        SonyStructure structure,
        ushort[] curve,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        switch (structure.Form)
        {
            case SonyForm.Uncompressed:
                PackedSamples.Decode(source, structure.Packed!, frame, context);
                break;
            case SonyForm.Columns:
                SonyDecoder.DecodeColumns(source, structure.Stream, structure.ActiveArea.Height, frame, context);
                break;
            case SonyForm.Blocks:
                SonyDecoder.DecodeBlocks(source, structure.Stream, curve, frame, context);
                break;
            default:
                structure.Tiles!.Decode(source, frame, context);
                break;
        }
    }

    private static RawCameraColor Color(VendorTiff tiff, double[] gains) =>
        VendorFacts.Color(Make, SonyStructure.CameraName(tiff), gains) with
        {
            Make = tiff.Make,
            Model = tiff.Model,
        };

    private static SonyPrivate.Facts ReadFacts(
        IByteSource source,
        VendorTiff tiff,
        SonyStructure structure,
        RawDecodeContext context
    ) =>
        structure.Picture is { } picture
            ? SonyPrivate.Read(source, tiff, picture, structure.Mosaic, context)
            : new SonyPrivate.Facts([], structure.A100Gains);

    private static FileLevels Levels(SonyStructure structure, int[] black)
    {
        const int LowDepth = 12;
        const int HighDepth = 14;
        const int WidestWithoutBlack = 3888;
        const int WidthWithoutBlack = 4600;
        const int MostLowBlack = 256;
        bool isLow = structure.Bits == LowDepth;
        if (black is [])
        {
            bool hasBlack = structure.Width > WidestWithoutBlack && structure.Width != WidthWithoutBlack;
            int level = hasBlack ? 128 << (structure.Bits - LowDepth) : 0;
            black = [level, level, level, level];
        }
        else if (isLow && black.Max() > MostLowBlack)
        {
            // Stated for 14 bits.
            black = Array.ConvertAll(black, level => level / 4);
        }

        // The table has these cameras' levels in 12 bits, as dcraw decodes them.
        return new FileLevels
        {
            Bits = structure.Bits,
            Black = black,
            DecodedWhite = structure.Bits == HighDepth ? (1 << HighDepth) - 1 : 0,
        };
    }
}
