using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Ocr;

/// <summary>One word an <see cref="IOcrEngine"/> read.</summary>
/// <param name="Separator">
/// What stands between the previous word and this one: empty for the first word, a line break for the first word of a later
/// line, usually a space otherwise.
/// </param>
/// <param name="Text">The word as it was read.</param>
/// <param name="Rect">Where it stands, in pixels of the picture.</param>
/// <param name="Scale">How much the picture was enlarged to read it; <paramref name="Rect"/> is already scaled back.</param>
public readonly record struct OcrWord(string Separator, string Text, AutoRect Rect, double Scale)
{
    /// <summary>The words of <paramref name="lines"/>, with <paramref name="space"/> between two of a line.</summary>
    internal static OcrWord[] Join(IEnumerable<IReadOnlyList<OcrTiles.Word>> lines, double scale, string space)
    {
        var words = new List<OcrWord>();
        foreach (var line in lines)
        {
            var separator = words.Count == 0 ? "" : "\r\n";
            foreach (var word in line)
            {
                words.Add(new OcrWord(separator, word.Text, word.Rect, scale));
                separator = space;
            }
        }
        return [.. words];
    }
}
