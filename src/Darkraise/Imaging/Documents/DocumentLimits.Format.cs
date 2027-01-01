using Darkraise.Imaging;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Hardening;

namespace Darkraise.Imaging.Documents;

public static partial class DocumentLimits
{
    public static void CheckDimensions(int width, int height)
    {
        if (width <= 0 || height <= 0 || width > MaxAxisPixels || height > MaxAxisPixels || (long)width * height > MaxTotalPixels)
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
            throw new MalformedFileException($"Declared layer count {count} exceeds the {MaxLayers} limit.");
    }

    internal static void CheckGroupDepth(int depth)
    {
        if (depth > MaxGroupDepth)
            throw new MalformedFileException($"{depth} groups lie in one another, over the limit of {MaxGroupDepth}.");
    }

    internal static string CopyName(string name)
    {
        const string End = " copy";
        return CutName(name, FormatCaps.LayerNameChars - End.Length) + End;
    }

    internal static string CutName(string name, int length)
    {
        if (name.Length <= length)
            return name;
        return name[..(char.IsHighSurrogate(name[length - 1]) ? length - 1 : length)];
    }
}
