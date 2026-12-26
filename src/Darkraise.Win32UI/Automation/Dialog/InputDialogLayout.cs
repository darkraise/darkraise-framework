using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Dialog;

/// <summary>The size of the input dialog's window and the places of its controls in it, in physical pixels.</summary>
internal readonly record struct InputDialogLayout(
    int Width,
    int Height,
    AutoRect Prompt,
    AutoRect Edit,
    AutoRect Ok,
    AutoRect Cancel
)
{
    const double UnscaledDpi = 96;
    const double UnscaledFontPixels = 12;

    /// <summary>
    /// Lays the dialog out for a monitor. Windows' own text size enlarges the message font beyond the display scale, and
    /// the whole dialog grows with it.
    /// </summary>
    internal static InputDialogLayout For(uint dpi, int fontPixels)
    {
        var scale = Math.Max(dpi / UnscaledDpi, fontPixels / UnscaledFontPixels);
        return new(
            Scaled(400),
            Scaled(160),
            Prompt: Place(12, 12, 360, 20),
            Edit: Place(12, 38, 360, 24),
            Ok: Place(206, 74, 80, 26),
            Cancel: Place(292, 74, 80, 26)
        );

        int Scaled(int value) => (int)Math.Round(value * scale, MidpointRounding.AwayFromZero);
        AutoRect Place(int x, int y, int width, int height) =>
            AutoRect.FromXYWH(Scaled(x), Scaled(y), Scaled(width), Scaled(height));
    }
}
