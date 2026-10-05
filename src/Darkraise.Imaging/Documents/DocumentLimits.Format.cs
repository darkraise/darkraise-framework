using Darkraise.Imaging.Formats;
using Darkraise.Imaging;

namespace Darkraise.Imaging.Documents;

public static partial class DocumentLimits
{
    public static void CheckDimensions(int width, int height)
    {
        if (
            width <= 0
            || height <= 0
            || width > MaxAxisPixels
            || height > MaxAxisPixels
            || (long)width * height > MaxTotalPixels
        )
            throw new MalformedFileException(
                $"Declared dimensions {width}x{height} exceed limits ({MaxAxisPixels}/axis, {MaxTotalPixels} px)."
            );
    }

    // Format-reader counterpart to ValidateLayerCount: same cap, but a typed MalformedFileException rather
    // than a DocumentLimitException, matching how CheckDimensions above reports a hostile READ (untrusted
    // file content) instead of a command that grew a live, already-trusted document.
    public static void CheckLayerCount(int count)
    {
        if (count > MaxLayers)
            throw new MalformedFileException(
                $"Declared layer count {count} exceeds the {MaxLayers} limit."
            );
    }
}
