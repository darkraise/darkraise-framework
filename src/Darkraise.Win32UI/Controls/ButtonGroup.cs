namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Joined horizontal row of buttons — mirrors the web template's
/// <c>&lt;ButtonGroup&gt;</c>. Children share the same baseline height,
/// no inter-button gap, and visually "merge" because the layout collapses
/// the spacing between them. Each button keeps its own variant and click
/// handler.
/// </summary>
/// <remarks>
/// The web template's ButtonGroup squashes adjacent button border-radii
/// (rounded only at the outer ends of the row). Win32UI's Button uses a
/// uniform CornerRadius so corners don't square automatically — accepted
/// as a Phase 1 limitation since the visual still reads as a connected
/// group due to the zero gap; full radius squashing would need per-corner
/// Button radius support.
/// </remarks>
public class ButtonGroup : Panel
{
    public ButtonGroup()
    {
        Padding = new Padding(0);
        Layout = new StackLayout(Orientation.Horizontal, spacing: 0)
        {
            Align = StackAlign.Stretch,
        };
    }
}
