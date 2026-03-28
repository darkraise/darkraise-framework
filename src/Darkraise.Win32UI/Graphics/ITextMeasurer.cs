namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// Measures text dimensions without requiring an active render target.
/// Used by <c>Label.MeasureOverride</c> and other controls that measure text
/// outside an <c>OnPaint</c> cycle.
/// </summary>
public interface ITextMeasurer
{
    /// <summary>
    /// Measure the bounding box of <paramref name="text"/> rendered with the given font parameters.
    /// </summary>
    /// <param name="text">The string to measure.</param>
    /// <param name="fontFamily">Font family name (e.g. "Segoe UI").</param>
    /// <param name="fontSize">Font size in pixels.</param>
    /// <param name="fontStyle">GDI+ font style flags: 0 = regular, 1 = bold, 2 = italic.</param>
    /// <param name="maxWidth">Maximum layout width for word-wrap measurement.</param>
    /// <returns>The measured width and height in pixels.</returns>
    (float Width, float Height) MeasureText(string text, string fontFamily, float fontSize,
        int fontStyle, float maxWidth = 10000f);
}
