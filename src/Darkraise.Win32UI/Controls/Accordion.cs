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
        Padding = new Padding(0);
        Layout = new StackLayout(Orientation.Vertical, 4);
    }

    /// <summary>
    /// When true, opening a pane auto-closes its siblings. Mirrors the
    /// web template's <c>type="single"</c>.
    /// </summary>
    public bool SingleExpansion { get; set; } = true;

    public Accordion AddPane(string title, Control content, bool startOpen = false)
    {
        var pane = new Collapsible { Title = title, Content = content, IsOpen = startOpen };
        if (SingleExpansion)
        {
            // Hook into mouse-down on the pane to coordinate with siblings.
            // Reading IsOpen post-click and closing peers — easier than
            // exposing an OpenChanged event on Collapsible for one consumer.
            pane.MouseExited += () => CoordinateSingleExpansion(pane);
        }
        Add(pane);
        return this;
    }

    private void CoordinateSingleExpansion(Collapsible justInteracted)
    {
        if (!justInteracted.IsOpen) return;
        foreach (var child in Children)
        {
            if (child is Collapsible c && !ReferenceEquals(c, justInteracted) && c.IsOpen)
                c.IsOpen = false;
        }
    }
}
