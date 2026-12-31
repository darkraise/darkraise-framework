namespace Darkraise.Win32UI.Theming;

/// <summary>
/// How strongly an input control's own outline (a text field, a combo box, an unchecked check box or radio) stands out
/// from what it rests on. <see cref="Standard"/> paints the structural <c>Border</c> and <c>BorderHover</c>;
/// <see cref="High"/> holds <see cref="ThemeTokens.ControlBorder"/> at 3:1 or more, and
/// <see cref="ThemeTokens.ControlBorderHover"/> at 4:1 or more, against the page, card, well and overlay surfaces.
/// Every other border is the same either way.
/// </summary>
public enum ControlBorderContrast
{
    Standard,
    High,
}
