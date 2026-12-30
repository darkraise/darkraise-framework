using System.Globalization;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Win32UI.Controls;

/// <summary>How a host shows the letters of a field's text, whose value keeps them as they were typed.</summary>
internal enum HostTextCase : byte
{
    AsTyped,
    Upper,
    Lower,
}

/// <summary>
/// The text of a field laid over a host's own, as a WebView's live editor is over the page's: the host's font, colour and
/// line height in place of the theme's, starting at the field's edge.
/// </summary>
/// <param name="Family">The font family.</param>
/// <param name="Size">The em size.</param>
/// <param name="FontStyle">Weight and slant, as the drawing contexts read them.</param>
/// <param name="Color">The colour of the text and the caret.</param>
/// <param name="LineHeight">The height of a line.</param>
/// <param name="Align">How much of a line's free width lies before its text.</param>
/// <param name="LetterSpacing">The space after each character; a field of several lines has none.</param>
/// <param name="Case">The case the text is shown in; a field of several lines shows it as it was typed.</param>
internal sealed record HostTextStyle(
    string Family,
    float Size,
    int FontStyle,
    Color Color,
    float LineHeight,
    float Align = 0,
    float LetterSpacing = default,
    HostTextCase Case = HostTextCase.AsTyped
)
{
    /// <summary>How far a line's text is from the left edge of its room; text that is wider starts there.</summary>
    internal float Offset(float room, float text) => Math.Max(0, room - text) * Align;

    /// <summary>A value as the host shows it, with each character at its own index.</summary>
    internal string Shown(string value) =>
        Case switch
        {
            HostTextCase.Upper => value.ToUpperInvariant(),
            HostTextCase.Lower => value.ToLowerInvariant(),
            _ => value,
        };

    /// <summary>
    /// The space after each character of a line. A line with letters of a right-to-left script has none: drawn one by one
    /// they would stand in the wrong order.
    /// </summary>
    internal float SpacingOf(string line) =>
        LetterSpacing != 0 && !line.AsSpan().ContainsAnyInRange('\u0590', '\u08FF') ? LetterSpacing : 0;
}

/// <summary>
/// A line with space between its characters, so that each is drawn on its own, where the text before it ends. A letter with
/// its marks is one character, and so is an emoji of several parts.
/// </summary>
/// <param name="text">The line as it is shown.</param>
/// <param name="widthOf">The width of a part of the line, the space after each of its characters included.</param>
internal sealed class SpacedLine(string text, Func<string, float> widthOf)
{
    private readonly int[] _starts = StringInfo.ParseCombiningCharacters(text);

    internal static int CharactersIn(ReadOnlySpan<char> part)
    {
        int count = 0;
        for (; !part.IsEmpty; count++)
            part = part[StringInfo.GetNextTextElementLength(part)..];
        return count;
    }

    /// <summary>The index nearest to a point: behind a character from the middle of its width and space on.</summary>
    internal int IndexAt(float x)
    {
        int low = 0;
        int high = _starts.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (x > (Width(0, middle) + Width(0, middle + 1)) / 2)
                low = middle + 1;
            else
                high = middle;
        }
        return Start(low);
    }

    /// <summary>The characters that show between two edges, and where each starts.</summary>
    /// <param name="left">The left edge, from the start of the line.</param>
    /// <param name="right">The right edge.</param>
    /// <param name="index">
    /// An index that shows. The others are looked for from there, so that a long line is measured once.
    /// </param>
    internal List<(string Text, float X)> Between(float left, float right, int index)
    {
        int near = Array.BinarySearch(_starts, index);
        near = near < 0 ? ~near : near;
        // A spacing below zero can leave a character less than a pixel, and the room would hold any number of those.
        int most = (int)Math.Max(0, right - left) + 1;
        int first = near;
        float nearX = Width(0, near);
        while (first > 0 && near - first < most && nearX - Width(first, near) > left)
            first--;
        float firstX = Width(0, first);
        List<(string Text, float X)> shown = [];
        for (int i = first; i < _starts.Length && i - first < most; i++)
        {
            float x = firstX + Width(first, i);
            if (x >= right)
                break;
            shown.Add((text[Start(i)..Start(i + 1)], x));
        }
        return shown;
    }

    private int Start(int character) => character < _starts.Length ? _starts[character] : text.Length;

    private float Width(int from, int to) => from < to ? widthOf(text[Start(from)..Start(to)]) : 0;
}
