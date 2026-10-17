namespace Darkraise.Imaging.Editor.Panels;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>The ink a curve channel is drawn in, wherever the editor names it: the plot, its axis bars and the buttons.</summary>
internal static class CurveChannelColors
{
    public static Color For(CurveChannel channel) =>
        channel switch
        {
            CurveChannel.Red => new Color(0xFF, 0x30, 0x30),
            CurveChannel.Green => new Color(0x30, 0xE0, 0x30),
            CurveChannel.Blue => new Color(0x40, 0x60, 0xFF),
            _ => new Color(0xFF, 0xFF, 0xFF),
        };
}
