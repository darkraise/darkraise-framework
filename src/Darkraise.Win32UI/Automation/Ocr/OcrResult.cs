using System.Text;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Ocr;

/// <summary>
/// Text on the screen with its place: everything read from a picture (<see cref="OcrFinder"/>'s <c>Recognize</c>), or the
/// words of one text that was found there (<c>Find</c>, <c>FindAll</c> and <c>Wait</c>).
/// </summary>
public sealed class OcrResult
{
    /// <summary>The words with what stands between them, line breaks included.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary><see cref="Text"/> with one space for each line break.</summary>
    public string TextForFind { get; init; } = string.Empty;

    /// <summary>
    /// The rectangle around the words, in pixels of the picture. Of a found text that runs over a line break, only the part
    /// on the line where it starts, so that the rectangle's centre lies on the text. Use <see cref="MouseClick"/> or
    /// <see cref="ScreenRect"/> for the place on the screen.
    /// </summary>
    public AutoRect Rect { get; init; }

    /// <summary>The words, in the order the engine read them. Of a found text, the whole words it touches.</summary>
    public OcrWord[] Words { get; init; } = [];

    /// <summary>The picture's left edge on the screen.</summary>
    public int ScreenOffsetX { get; init; }

    /// <summary>The picture's top edge on the screen.</summary>
    public int ScreenOffsetY { get; init; }

    /// <summary><see cref="Rect"/> on the screen.</summary>
    public AutoRect ScreenRect => Rect.Offset(ScreenOffsetX, ScreenOffsetY);

    /// <summary>Clicks the centre of <see cref="ScreenRect"/>.</summary>
    public void MouseClick() => Mouse.Click(ScreenRect.Center);

    /// <summary>One result of all <paramref name="words"/>, or null when there are none.</summary>
    /// <param name="words">The words an engine read, with places in pixels of the picture.</param>
    /// <param name="screenOrigin">The picture's top left corner on the screen; (0, 0) when left out.</param>
    public static OcrResult? FromWords(OcrWord[] words, AutoPoint screenOrigin = default) =>
        words.Length == 0 ? null : Create(words, words, screenOrigin);

    /// <summary>A text found in a picture, made of <paramref name="words"/>, of which there is at least one.</summary>
    internal static OcrResult FromMatch(OcrWord[] words, AutoPoint screenOrigin)
    {
        words = [words[0] with { Separator = "" }, .. words[1..]];
        var nextLine = Array.FindIndex(words, w => IsLineBreak(w.Separator));
        return Create(words, nextLine < 0 ? words : words[..nextLine], screenOrigin);
    }

    /// <summary><paramref name="separator"/>, or a space when it breaks the line.</summary>
    internal static string OnOneLine(string separator) => IsLineBreak(separator) ? " " : separator;

    private static bool IsLineBreak(string separator) => separator.AsSpan().ContainsAny('\r', '\n');

    private static OcrResult Create(OcrWord[] words, OcrWord[] placed, AutoPoint screenOrigin)
    {
        var text = new StringBuilder();
        var textForFind = new StringBuilder();
        foreach (var word in words)
        {
            text.Append(word.Separator).Append(word.Text);
            textForFind.Append(OnOneLine(word.Separator)).Append(word.Text);
        }

        return new OcrResult
        {
            Text = text.ToString(),
            TextForFind = textForFind.ToString(),
            Rect = new AutoRect(
                placed.Min(w => w.Rect.Left),
                placed.Min(w => w.Rect.Top),
                placed.Max(w => w.Rect.Right),
                placed.Max(w => w.Rect.Bottom)
            ),
            Words = words,
            ScreenOffsetX = screenOrigin.X,
            ScreenOffsetY = screenOrigin.Y,
        };
    }
}
