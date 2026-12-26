using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>
/// Reads Hasselblad's 3FR and FFF files, compressed or in words. Of an FFF that holds several shots of one scene the first
/// is read.
/// </summary>
internal sealed class HasselbladReader : IRawFormatReader
{
    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.HasselbladFff];

    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context) =>
        HasselbladFile.ReadColor(VendorTiff.Open(source, 0, context), source, context);

    public SizeI ReadSize(IByteSource source, RawDecodeContext context)
    {
        RectI crop = HasselbladFile.Read(source, context).Facts.Crop;
        return new SizeI(crop.Width, crop.Height);
    }

    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        HasselbladFile file = HasselbladFile.Read(source, context);
        RawFrame frame = RawFrame.Create(file.Width, file.Height, 1, false, file.Facts, context.Limits);
        try
        {
            if (file.IsCompressed)
                HasselbladDecoder.Decode(source, file, frame, context);
            else
                PackedSamples.Decode(source, Words(file), frame, context);
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context) =>
        HasselbladFile.ReadPreviews(source, context);

    private static PackedLayout Words(HasselbladFile file) =>
        new(file.Offset, file.Width * 2L, 16, 1) { IsWords = true, BigEndianWords = !file.LittleEndian };
}
