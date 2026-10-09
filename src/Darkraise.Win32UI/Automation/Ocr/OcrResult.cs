using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Ocr;

public sealed class OcrResult
{
    public string Text { get; init; } = string.Empty;
    public string TextForFind { get; init; } = string.Empty;

    /// <summary>
    /// Bounding rectangle in image-relative coordinates (relative to the captured region).
    /// Use <see cref="MouseClick"/> or <see cref="ScreenRect"/> for screen-space operations.
    /// </summary>
    public AutoRect Rect { get; init; }

    public OcrWord[] Words { get; init; } = [];

    /// <summary>
    /// Screen-space X offset of the top-left corner of the capture region.
    /// Set by <see cref="OcrFinder"/> when the result is created from a screen area or window capture.
    /// </summary>
    public int ScreenOffsetX { get; init; }

    /// <summary>
    /// Screen-space Y offset of the top-left corner of the capture region.
    /// Set by <see cref="OcrFinder"/> when the result is created from a screen area or window capture.
    /// </summary>
    public int ScreenOffsetY { get; init; }

    /// <summary>
    /// Bounding rectangle in screen coordinates, derived by adding the capture-region origin to <see cref="Rect"/>.
    /// </summary>
    public AutoRect ScreenRect =>
        new(Rect.Left + ScreenOffsetX, Rect.Top + ScreenOffsetY, Rect.Right + ScreenOffsetX, Rect.Bottom + ScreenOffsetY);

    /// <summary>
    /// Clicks the center of the matched text in screen coordinates.
    /// </summary>
    public void MouseClick()
    {
        var sr = ScreenRect;
        Mouse.Click(new AutoPoint((sr.Left + sr.Right) / 2, (sr.Top + sr.Bottom) / 2));
    }

    /// <summary>
    /// Builds an <see cref="OcrResult"/> from an array of recognized words.
    /// </summary>
    /// <param name="words">Words returned by the OCR engine, in image-relative coordinates.</param>
    /// <param name="screenOrigin">
    /// Screen-space position of the top-left corner of the captured image.
    /// Used to translate image coordinates to screen coordinates for <see cref="MouseClick"/>.
    /// Pass <see langword="default"/> (or omit) when the capture covers the full screen starting at (0,0).
    /// </param>
    public static OcrResult? FromWords(OcrWord[] words, AutoPoint screenOrigin = default)
    {
        if (words.Length == 0)
            return null;

        var textBuilder = new System.Text.StringBuilder();
        var findBuilder = new System.Text.StringBuilder();

        int left = int.MaxValue,
            top = int.MaxValue,
            right = int.MinValue,
            bottom = int.MinValue;

        foreach (var word in words)
        {
            textBuilder.Append(word.Separator).Append(word.Text);

            var sep = word.Separator;
            if (sep.Contains('\r') || sep.Contains('\n'))
                sep = " ";
            findBuilder.Append(sep).Append(word.Text);

            var r = word.Rect;
            if (r.Left < left)
                left = r.Left;
            if (r.Top < top)
                top = r.Top;
            if (r.Right > right)
                right = r.Right;
            if (r.Bottom > bottom)
                bottom = r.Bottom;
        }

        return new OcrResult
        {
            Text = textBuilder.ToString(),
            TextForFind = findBuilder.ToString(),
            Rect = new AutoRect(left, top, right, bottom),
            Words = words,
            ScreenOffsetX = screenOrigin.X,
            ScreenOffsetY = screenOrigin.Y,
        };
    }
}
