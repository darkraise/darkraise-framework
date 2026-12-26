using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>The previews of the medium format makers: rows of 8-bit red, green and blue, beside any JPEG stream.</summary>
internal static class RgbPreviews
{
    /// <summary>Every preview of the directories that lies in the file.</summary>
    public static IReadOnlyList<RawPreview> Read(VendorTiff tiff, long fileLength)
    {
        List<RawPreview> previews = [.. tiff.Previews()];
        foreach (TiffIfd directory in tiff.Directories)
        {
            const ushort Rgb = 2;
            bool isRgb =
                tiff.Values(directory, 258) is [8, 8, 8]
                && tiff.Values(directory, 259) is [1]
                && tiff.Values(directory, 262) is [Rgb]
                && tiff.Values(directory, 277) is [3];
            if (
                !isRgb
                || tiff.Values(directory, 256) is not [> 0 and <= ushort.MaxValue and var width]
                || tiff.Values(directory, 257) is not [> 0 and <= ushort.MaxValue and var height]
                || tiff.Values(directory, 273) is not [> 0 and var offset]
            )
            {
                continue;
            }

            ulong length = width * height * 3;
            if (length > (ulong)fileLength || offset > (ulong)fileLength - length || previews.Exists(Starts))
                continue;

            previews.Add(
                new RawPreview(RawPreviewKind.Rgb8, (long)offset, (long)length, (int)width, (int)height, tiff.Orientation)
            );

            bool Starts(RawPreview other) => other.Offset == (long)offset;
        }

        return previews;
    }
}
