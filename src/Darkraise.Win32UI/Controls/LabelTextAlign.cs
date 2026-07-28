namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Horizontal alignment of a <see cref="Field"/>'s label text within its label strip. Applies in
/// both the Horizontal orientation's left column and the Vertical orientation's top strip — but the
/// Vertical strip is NOT reliably the same width as the input beneath it: Field itself stretches to
/// fill a Stretch-aligned outer container while an Input with an explicit <c>Width</c> does not
/// stretch with it, so <see cref="Left"/> always paints across Field's own box (byte-identical to
/// before this property existed) while <see cref="Center"/>/<see cref="Right"/> track the Input's
/// own arranged width instead, or they would visually detach from the input they label. See
/// <see cref="Field.LabelTextAlign"/> for the full reasoning.
/// </summary>
public enum LabelTextAlign
{
    /// <summary>Left-aligned against the strip's near edge. The default; matches every Field
    /// painted before this property existed.</summary>
    Left,

    /// <summary>Centred within the strip — the Input's own arranged width in Vertical mode, not
    /// necessarily Field's, see the type doc.</summary>
    Center,

    /// <summary>Right-aligned against the strip's far edge — the Input's own arranged width in
    /// Vertical mode, not necessarily Field's, see the type doc.</summary>
    Right,
}
