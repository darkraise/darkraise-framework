using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Ocr;

/// <summary>Reads the words of a picture. An engine can be called from several threads at once.</summary>
/// <remarks>
/// An empty answer means the engine looked and saw no text. An engine that cannot look, because a language or the
/// recogniser itself is missing or the picture has no pixels, throws an <see cref="AutomationException"/> that says why.
/// </remarks>
public interface IOcrEngine
{
    /// <summary>Reads the words of <paramref name="image"/>.</summary>
    /// <param name="image">The picture to read; its alpha channel is ignored.</param>
    /// <param name="scale">
    /// How much the picture is enlarged before it is read, or 0 for the first of <see cref="AutomaticScales"/>. Small text
    /// is read better enlarged.
    /// </param>
    /// <param name="cancellationToken">Ends the call at once with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>The words, line by line, with rectangles in pixels of <paramref name="image"/> whatever the scale.</returns>
    /// <exception cref="AutomationException">The engine cannot read; the message says why.</exception>
    OcrWord[] Recognize(ImageData image, double scale, CancellationToken cancellationToken = default);

    /// <summary>
    /// The scales worth trying for a picture of this size when the caller names none, the best one first.
    /// <see cref="OcrFinder"/> goes on to the next one while the text is not found.
    /// </summary>
    /// <param name="width">The picture's width in pixels.</param>
    /// <param name="height">The picture's height in pixels.</param>
    IReadOnlyList<double> AutomaticScales(int width, int height) => [1];

    /// <summary>The smallest upright rectangle around four corners, for an engine that answers with a polygon.</summary>
    static AutoRect PolyToRect(int x1, int y1, int x2, int y2, int x3, int y3, int x4, int y4)
    {
        var left = Math.Min(Math.Min(x1, x2), Math.Min(x3, x4));
        var top = Math.Min(Math.Min(y1, y2), Math.Min(y3, y4));
        var right = Math.Max(Math.Max(x1, x2), Math.Max(x3, x4));
        var bottom = Math.Max(Math.Max(y1, y2), Math.Max(y3, y4));
        return new AutoRect(left, top, right, bottom);
    }
}
