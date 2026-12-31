using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Nikon;

/// <summary>
/// Reads Nikon's NEF and NRW files: uncompressed, lossless and lossy ones, and the small raw of three colours a pixel. High
/// Efficiency files are refused by name.
/// </summary>
internal sealed class NikonReader : IRawFormatReader
{
    /// <summary>The maker's name as <see cref="VendorTiff.Make"/> gives it.</summary>
    public const string Make = "Nikon";

    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.NikonNef];

    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        return Color(tiff, NikonStructure.Read(source, tiff, context));
    }

    public SizeI ReadSize(IByteSource source, RawDecodeContext context)
    {
        RectI crop = NikonStructure.Read(source, VendorTiff.Open(source, 0, context), context).Crop;
        return new SizeI(crop.Width, crop.Height);
    }

    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        NikonStructure structure = NikonStructure.Read(source, tiff, context);
        bool isCompressed = structure.Packed is null && structure.Channels == 1;
        NikonCurve? curve = isCompressed ? NikonCurve.Read(source, structure.Note, structure.Bits) : null;
        var facts = new RawFrameFacts
        {
            Mosaic = structure.Mosaic,
            ActiveArea = structure.ActiveArea,
            Crop = structure.Crop,
            Levels = Levels(tiff, structure),
            Color = Color(tiff, structure),
            Orientation = tiff.Orientation,
        };

        RawFrame frame = RawFrame.Create(structure.Width, structure.Height, structure.Channels, false, facts, context.Limits);
        try
        {
            if (structure.Packed is { } layout)
                PackedSamples.Decode(source, layout, frame, context);
            else if (curve is not null)
                NikonDecoder.Decode(source, structure.Stream, curve, structure.ActiveArea.Height, frame, context);
            else
                LaterDecoders.NikonSmall(source, structure.Stream, frame, context);
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = VendorTiff.Open(source, 0, context);
        IReadOnlyList<RawPreview> previews = tiff.Previews();
        return NotePreview(source, tiff) is { } preview && !previews.Any(other => other.Offset == preview.Offset)
            ? [.. previews, preview]
            : previews;
    }

    private static RawLevels Levels(VendorTiff tiff, NikonStructure structure)
    {
        // The small raw's camera is in the table with the levels of its sensor.
        const int SmallWhite = 16_383;
        FileLevels levels =
            structure.Channels == 3
                ? new FileLevels
                {
                    Bits = 14,
                    Channels = 3,
                    BlackColumns = 1,
                    BlackRows = 1,
                    DecodedWhite = SmallWhite,
                }
                : NikonLevels.Read(structure.Note, tiff.Model, structure.Bits);
        return VendorFacts.Levels(Make, tiff.Model, levels);
    }

    private static RawCameraColor Color(VendorTiff tiff, NikonStructure structure) =>
        structure.Channels == 3
            ? CameraColorBuilder.WithoutMatrix([1, 1, 1], Make, tiff.Model)
            : VendorFacts.Color(Make, tiff.Model, NikonGains.Read(structure.Note, tiff.Model));

    // Older cameras name their preview in the note alone.
    private static RawPreview? NotePreview(IByteSource source, VendorTiff tiff)
    {
        const ushort Directory = 0x11;
        const ushort JpegOffset = 513;
        const ushort JpegLength = 514;
        if (
            tiff.OpenMakerNote()?.Directory(Directory) is not { } directory
            || directory.Integers(JpegOffset) is not [> 0 and var start]
            || directory.Integers(JpegLength) is not [> 0 and var length]
            || start > source.Length - directory.Base
            || length > source.Length - directory.Base - start
        )
        {
            return null;
        }

        long offset = directory.Base + start;
        return JpegFrame.Read(source, offset, length) is { IsLossless: false } jpeg
            ? new RawPreview(RawPreviewKind.Jpeg, offset, length, jpeg.Width, jpeg.Height, tiff.Orientation)
            : null;
    }
}
