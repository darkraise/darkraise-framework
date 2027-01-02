using Darkraise.Imaging.Documents;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats;

/// <summary>
/// What one read of a PSD or a .dfp may cost, on top of the fixed caps of <see cref="DocumentLimits"/>, which hold in
/// every read. <paramref name="MaxDecodedBytes"/> counts work: every channel plane and composite band of a PSD, and
/// of a .dfp the bytes its tile chunks inflate to and, apart from them, those its tiles decode to.
/// </summary>
internal sealed record FormatReadLimits(long MaxCanvasPixels, int MaxLayers, long MaxDecodedBytes)
{
    public static FormatReadLimits Default { get; } = new(DocumentLimits.MaxTotalPixels, DocumentLimits.MaxLayers, long.MaxValue);

    internal void CheckDimensions(int width, int height)
    {
        DocumentLimits.CheckDimensions(width, height);
        if ((long)width * height > MaxCanvasPixels)
            throw new MalformedFileException($"Declared dimensions {width}x{height} exceed the {MaxCanvasPixels} px limit.");
    }

    internal void CheckLayerCount(int count)
    {
        DocumentLimits.CheckLayerCount(count);
        if (count > MaxLayers)
            throw new MalformedFileException($"Declared layer count {count} exceeds the {MaxLayers} limit.");
    }

    /// <summary>Adds work to a read's running total, refusing it before it is done.</summary>
    internal void Charge(ref long decoded, long bytes)
    {
        if (bytes > MaxDecodedBytes - decoded)
            throw new LimitExceededException($"The file decodes to more than the {MaxDecodedBytes}-byte limit.");
        decoded += bytes;
    }
}
