namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Vertical placement of a horizontal <see cref="Field"/>'s label within the left column beside
/// its input. Ignored in the vertical orientation, where the label always sits in the top strip.
/// </summary>
public enum LabelAlign
{
    /// <summary>Top-aligned — the label sits level with the top of the input column, tracking the
    /// first line of a multi-line input. The default; centring is wrong against a tall Textarea.</summary>
    Start,

    /// <summary>Vertically centred against the whole input column — reads best beside a single-line
    /// input.</summary>
    Center,
}
