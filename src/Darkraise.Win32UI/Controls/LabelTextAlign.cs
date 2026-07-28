namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Horizontal alignment of a <see cref="Field"/>'s label text within its label strip. Applies in
/// both the Horizontal orientation's left column and the Vertical orientation's top strip — the top
/// strip already spans the same width as the input beneath it (not a narrower column), so the
/// mapping is trivially consistent in either orientation and is deliberately NOT skipped in
/// Vertical mode. See <see cref="Field.LabelTextAlign"/> for the full reasoning.
/// </summary>
public enum LabelTextAlign
{
    /// <summary>Left-aligned against the strip's near edge. The default; matches every Field
    /// painted before this property existed.</summary>
    Left,

    /// <summary>Centred within the strip.</summary>
    Center,

    /// <summary>Right-aligned against the strip's far edge.</summary>
    Right,
}
