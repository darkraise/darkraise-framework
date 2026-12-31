using Darkraise.Imaging.Primitives;

namespace Darkraise.Ocr.Layout;

/// <summary>Letters that are on one line.</summary>
internal sealed class LetterLine
{
    internal List<RectI> Letters { get; } = [];
    internal double Top { get; private set; }
    internal double Bottom { get; private set; }

    internal double Middle => (Top + Bottom) / 2;

    internal void Add(RectI letter)
    {
        // Follows a line that is not quite level, and is not led astray by one high letter.
        double share = Letters.Count == 0 ? 1 : Math.Max(1.0 / (Letters.Count + 1), 0.15);
        Top += share * (letter.Y - Top);
        Bottom += share * (letter.Bottom - Bottom);
        Letters.Add(letter);
    }

    /// <summary>How much of the lower of the two is beside the other.</summary>
    internal double Overlap(double top, double bottom) =>
        (Math.Min(Bottom, bottom) - Math.Max(Top, top)) / Math.Max(Math.Min(Bottom - Top, bottom - top), 1);
}
