using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Dng;

/// <summary>Reads DNG files, versions 1.0 to 1.7.1, and nothing that needs a later backward version.</summary>
internal sealed class DngReader : IRawFormatReader
{
    // Two bits of Deflate stand for at most 258 bytes.
    private const int MostInflation = 1032;

    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.Dng];

    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context)
    {
        DngFile file = DngFile.Open(source, context);
        DngPicture picture = DngPicture.Read(file.FindRaw(), context.Limits);
        return DngColor.Read(file.First, picture.HasColor);
    }

    public SizeI ReadSize(IByteSource source, RawDecodeContext context)
    {
        DngStructure raw = DngStructure.Read(source, context);
        SizeI frame = DngTrims.Apply(raw.StoredOpcodes, new SizeI(raw.Picture.Width, raw.Picture.Height));
        RectI active = RectI.Intersect(raw.Facts.ActiveArea, new RectI(0, 0, frame.Width, frame.Height));
        SizeI picture = DngTrims.Apply(raw.LinearOpcodes, new SizeI(active.Width, active.Height));
        picture = DngTrims.Apply(raw.PictureOpcodes, picture);
        RectI crop = RectI.Intersect(raw.Facts.Crop, new RectI(0, 0, picture.Width, picture.Height));
        return crop.IsEmpty
            ? throw new MalformedFileException("The trimmed raw picture holds nothing of the default crop.")
            : new SizeI(crop.Width, crop.Height);
    }

    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        DngStructure raw = DngStructure.Read(source, context);
        RawSegmentLayout layout = raw.ReadLayout(context.Limits);

        // Before the frame is rented, since a small file can declare a picture of any size.
        RawSegments.Check(source, layout, raw.Picture.Width, raw.Picture.Height, raw.Picture.IsFloat, context.Limits);
        CheckStored(source, raw.Picture, layout, context);
        int channels = raw.Picture.Channels;
        RawFrameFacts facts = raw.Facts with
        {
            StoredCorrections = Corrections(raw.StoredOpcodes, 1, channels),
            LinearCorrections = Corrections(raw.LinearOpcodes, 2, channels),
            PictureCorrections = Corrections(raw.PictureOpcodes, 3, raw.Picture.IsMosaic ? 3 : channels),
        };

        DecodeLimits rest = context.Limits with
        {
            MaxDecompressedBytes = context.Limits.MaxDecompressedBytes - DngLayout.HeldBytes(layout),
        };
        RawFrame frame = RawFrame.Create(raw.Picture.Width, raw.Picture.Height, channels, raw.Picture.FrameIsFloat, facts, rest);
        try
        {
            RawSegments.Decode(source, layout, frame, context with { Limits = rest });
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context) =>
        DngPreviews.Read(DngFile.Open(source, context), source.Length);

    private static IReadOnlyList<RawCorrection> Corrections(byte[] list, int number, int channels) =>
        list.Length == 0 ? [] : DngOpcodeList.Parse(list, number, channels);

    // The other compressions have no least size: a lossy one can say in a few bytes that a picture of any size is grey.
    private static void CheckStored(IByteSource source, in DngPicture picture, RawSegmentLayout layout, RawDecodeContext context)
    {
        Int128 samples = (Int128)picture.Width * picture.Height * picture.Channels;
        Int128 leastBits = layout.Compression switch
        {
            1 => samples * picture.Bits,
            7 when IsLosslessJpeg(source, picture, layout, context) => samples,
            8 or 32946 => samples * picture.Bits / MostInflation,

            // The lowest bands of three wavelet levels, a 64th of the samples, are stored as numbers of 8 bits or more.
            9 => samples / 8,
            _ => 0,
        };
        Int128 stored = 0;
        foreach (long bytes in layout.ByteCounts)
            stored += bytes;
        if (stored * 8 < leastBits)
        {
            throw new MalformedFileException(
                $"The {picture.Width}x{picture.Height} raw picture has {stored} bytes of samples, too few for TIFF compression {layout.Compression}."
            );
        }
    }

    // A file uses one of the two forms of compression 7 for all its segments. The lossless one spends a bit or more on every
    // sample.
    private static bool IsLosslessJpeg(
        IByteSource source,
        in DngPicture picture,
        RawSegmentLayout layout,
        RawDecodeContext context
    )
    {
        long mostSamples = 2L * layout.SegmentWidth * layout.SegmentHeight * picture.Channels;
        using LosslessJpegReader? first = LosslessJpegReader.TryOpen(
            source,
            layout.Offsets[0],
            layout.ByteCounts[0],
            mostSamples,
            layout.Category16HasBits,
            context,
            null,
            null
        );
        return first is not null;
    }
}
