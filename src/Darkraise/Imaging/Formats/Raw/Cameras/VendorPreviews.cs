using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>JPEG previews that a maker names outside the directories <see cref="VendorTiff.Previews"/> reads.</summary>
internal static class VendorPreviews
{
    /// <summary>A preview, or null when the range is not in the file or starts no JPEG picture.</summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">The first byte in the file.</param>
    /// <param name="length">The bytes.</param>
    /// <param name="orientation">The file's orientation, 1-8.</param>
    public static RawPreview? Find(IByteSource source, long offset, ulong length, int orientation)
    {
        if (offset <= 0 || offset >= source.Length || length == 0 || length > (ulong)(source.Length - offset))
            return null;

        return JpegFrame.Read(source, offset, (long)length) is { IsLossless: false } frame
            ? new RawPreview(RawPreviewKind.Jpeg, offset, (long)length, frame.Width, frame.Height, orientation)
            : null;
    }
}
