using Darkraise.Imaging.Formats.Wic;

namespace Darkraise.Imaging.Tests.Formats;

// Reads a single EXIF ushort tag out of encoded bytes, so a test can check that a metadata block
// survived an export without opening a document or decoding any pixels.
internal static class WicProbe
{
    public static int? ReadUShortTag(WicFactory factory, byte[] bytes, ushort tag) =>
        new WicDecoder(factory).ReadFrameMetadata(
            bytes,
            frame => WicMetadata.ReadUShortTag(frame, tag)
        );
}
