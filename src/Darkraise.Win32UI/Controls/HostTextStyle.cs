using Darkraise.Win32UI.Graphics;

namespace Darkraise.Win32UI.Controls;

/// <summary>
/// The text of a field laid over a host's own, as a WebView's live editor is over the page's: the host's font, colour and
/// line height in place of the theme's, starting at the field's edge.
/// </summary>
/// <param name="Family">The font family.</param>
/// <param name="Size">The em size.</param>
/// <param name="FontStyle">Weight and slant, as the drawing contexts read them.</param>
/// <param name="Color">The colour of the text and the caret.</param>
/// <param name="LineHeight">The height of a line.</param>
internal sealed record HostTextStyle(string Family, float Size, int FontStyle, Color Color, float LineHeight);
