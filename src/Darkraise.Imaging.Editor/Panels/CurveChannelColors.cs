using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Panels;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>The colour of each curve channel, wherever the editor names it: the plot, its axis bars and the buttons.</summary>
internal static class CurveChannelColors
{
    /// <summary>
    /// The channel's ink for a line or a dot on a themed surface. The composite is white in <see cref="For"/>, which a
    /// light surface swallows, so it takes the theme's foreground there.
    /// </summary>
    public static Color Ink(CurveChannel channel, ThemeTokens tokens) =>
        channel == CurveChannel.Composite ? tokens.Foreground : For(channel);

    public static Color For(CurveChannel channel) =>
        channel switch
        {
            CurveChannel.Red => new Color(0xFF, 0x30, 0x30),
            CurveChannel.Green => new Color(0x30, 0xE0, 0x30),
            CurveChannel.Blue => new Color(0x40, 0x60, 0xFF),
            _ => new Color(0xFF, 0xFF, 0xFF),
        };
}
