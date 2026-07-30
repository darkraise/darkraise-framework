namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Vertical placement of a horizontal <see cref="Field"/>'s label within the left column beside
/// its input. Ignored in the vertical orientation, where the label always sits in the top strip.
/// </summary>
public enum LabelAlign
{
    /// <summary>Top-aligned — the label sits level with the top of the input column, tracking the
    /// first line of a multi-line input. Field's own default before <see cref="Darkraise.Win32UI.Layout.Orientation.Horizontal"/>
    /// promotes it to <see cref="Center"/>; centring is wrong against a tall Textarea, so it remains
    /// available there too.</summary>
    Start,

    /// <summary>Vertically centred against the input's own arranged height — reads best beside a
    /// single-line input. The <see cref="Darkraise.Win32UI.Layout.Orientation.Horizontal"/> default.</summary>
    Center,
}
