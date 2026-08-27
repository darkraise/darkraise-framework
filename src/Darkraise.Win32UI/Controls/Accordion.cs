namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Collection of <see cref="Collapsible"/> panes — mirrors the web
/// template's <c>&lt;Accordion&gt;</c>. When
/// <see cref="SingleExpansion"/> is true (default), opening one pane
/// closes the others; otherwise multiple can be open at once.
/// </summary>
public class Accordion : Panel
{
    public Accordion()
    {
        Padding = Padding.Zero;
        Layout = new StackLayout(Orientation.Vertical, Tokens.SpacingXs);
    }

    /// <summary>
    /// When true, opening a pane auto-closes its siblings. Mirrors the
    /// web template's <c>type="single"</c>.
    /// </summary>
    public bool SingleExpansion { get; set; } = true;

    public override Size MeasureOverride(Size available)
    {
        // Height is content-driven (sum of pane heights) so the hosting layout
        // and scroll range track panes expanding/collapsing. A plain Panel would
        // short-circuit to the explicit Height and pin the accordion's measured
        // size, freezing the host scroll range and spilling content unclipped.
        // An explicit Width is still honoured.
        int w = HasExplicitWidth ? AuthoredWidth : System.Math.Max(available.Width, 0);
        var measured = Layout!.Measure(Children, new Size(w, int.MaxValue), Padding);
        return new Size(HasExplicitWidth ? AuthoredWidth : measured.Width, measured.Height);
    }

    public Accordion AddPane(string title, Control content, bool startOpen = false)
    {
        var pane = new Collapsible
        {
            // Set first: Padding (which reserves the header strip) is recomputed from HeaderHeight
            // in LargeHeader's setter, so it must land before Content/IsOpen can trigger a layout.
            LargeHeader = true,
            Title = title,
            Content = content,
            IsOpen = startOpen,
        };
        if (SingleExpansion)
        {
            // Collapse siblings the instant a pane's open state changes, so the
            // close happens on the same click that opened this pane — not on a
            // later input event.
            pane.OpenChanged += _ => CoordinateSingleExpansion(pane);
        }
        Add(pane);
        return this;
    }

    private void CoordinateSingleExpansion(Collapsible justInteracted)
    {
        if (!justInteracted.IsOpen)
            return;
        foreach (var child in Children)
        {
            if (child is Collapsible c && !ReferenceEquals(c, justInteracted) && c.IsOpen)
                c.IsOpen = false;
        }
    }
}
