namespace Darkraise.Win32UI.Layout;

public enum DockPosition
{
    Top,
    Bottom,
    Left,
    Right,
    Fill,
}

public class DockLayout : ILayoutManager
{
    private readonly Dictionary<Controls.Control, DockPosition> _dockPositions = [];

    /// <summary>
    /// Dock applied to children that have no explicit position set. Defaults to
    /// <see cref="DockPosition.Fill"/> to preserve the original behavior; the
    /// WPF-style <c>DockPanel</c> control sets this to <see cref="DockPosition.Left"/>.
    /// </summary>
    public DockPosition DefaultPosition { get; set; } = DockPosition.Fill;

    /// <summary>
    /// When true, the last visible child fills the remaining space regardless of
    /// its own dock (WPF <c>DockPanel.LastChildFill</c>). Off by default so the
    /// existing <see cref="Darkraise.Win32UI.Builder.View"/> docking helpers behave as before.
    /// </summary>
    public bool LastChildFill { get; set; }

    public void SetDockPosition(Controls.Control control, DockPosition position) => _dockPositions[control] = position;

    public DockPosition GetDockPosition(Controls.Control control) => _dockPositions.GetValueOrDefault(control, DefaultPosition);

    public void RemoveDockPosition(Controls.Control control) => _dockPositions.Remove(control);

    public void OnChildRemoved(Controls.Control child) => _dockPositions.Remove(child);

    private static int LastVisibleIndex(IReadOnlyList<Controls.Control> children)
    {
        for (int i = children.Count - 1; i >= 0; i--)
            if (children[i].Visible)
                return i;
        return -1;
    }

    private DockPosition EffectiveDock(IReadOnlyList<Controls.Control> children, int index) =>
        LastChildFill && index == LastVisibleIndex(children) ? DockPosition.Fill : GetDockPosition(children[index]);

    /// <remarks>
    /// Two quantities per axis, as WPF's <c>DockPanel</c> keeps them. The ACCUMULATED extent is the
    /// band a docked child consumed and nothing after it may reuse; the DESIRED extent is the widest
    /// (tallest) any single child reached. A child is therefore measured against what its own axis
    /// has left, and contributes accumulated + its own on the axis it does not consume — a Fill child
    /// most of all, since it sits BESIDE nothing and BELOW everything already docked. Collapsing the
    /// two into one running total is what made a docked footer free: the container reported the fill
    /// child's height alone, and Arrange then took the footer's band back out of it.
    /// </remarks>
    public Size Measure(IReadOnlyList<Controls.Control> children, Size available, Padding padding)
    {
        int consumedWidth = padding.Horizontal;
        int consumedHeight = padding.Vertical;
        int desiredWidth = padding.Horizontal;
        int desiredHeight = padding.Vertical;
        int remainingW = available.Width - padding.Horizontal;
        int remainingH = available.Height - padding.Vertical;

        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.Visible)
                continue;

            var dock = EffectiveDock(children, i);
            var margin = child.Margin;
            var offered = MarginMath.Shrink(new Size(Math.Max(remainingW, 0), Math.Max(remainingH, 0)), margin);
            var desired = MarginMath.Grow(child.Measure(offered), margin);

            switch (dock)
            {
                case DockPosition.Top:
                case DockPosition.Bottom:
                    consumedHeight += desired.Height;
                    remainingH -= desired.Height;
                    desiredHeight = Math.Max(desiredHeight, consumedHeight);
                    desiredWidth = Math.Max(desiredWidth, consumedWidth + desired.Width);
                    break;
                case DockPosition.Left:
                case DockPosition.Right:
                    consumedWidth += desired.Width;
                    remainingW -= desired.Width;
                    desiredWidth = Math.Max(desiredWidth, consumedWidth);
                    desiredHeight = Math.Max(desiredHeight, consumedHeight + desired.Height);
                    break;
                case DockPosition.Fill:
                    desiredWidth = Math.Max(desiredWidth, consumedWidth + desired.Width);
                    desiredHeight = Math.Max(desiredHeight, consumedHeight + desired.Height);
                    break;
            }
        }

        return new Size(desiredWidth, desiredHeight);
    }

    public void Arrange(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding)
    {
        var remaining = new Rectangle(
            bounds.X + padding.Left,
            bounds.Y + padding.Top,
            bounds.Width - padding.Horizontal,
            bounds.Height - padding.Vertical
        );

        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.Visible)
                continue;

            var dock = EffectiveDock(children, i);
            // Children whose combined desired size exceeds the container leave `remaining`
            // negative, and a negative width/height propagates into measure and arrange as
            // inverted rectangles. Clamp so the overflow simply gets no space.
            if (remaining.Width <= 0 || remaining.Height <= 0)
                remaining = new Rectangle(remaining.X, remaining.Y, Math.Max(0, remaining.Width), Math.Max(0, remaining.Height));

            var margin = child.Margin;
            var slot = MarginMath.Deflate(remaining, margin);
            var desired = child.Measure(new Size(slot.Width, slot.Height));
            desired = new Size(Math.Min(desired.Width, slot.Width), Math.Min(desired.Height, slot.Height));
            int usedWidth = Math.Min(desired.Width + margin.Horizontal, remaining.Width);
            int usedHeight = Math.Min(desired.Height + margin.Vertical, remaining.Height);

            switch (dock)
            {
                case DockPosition.Top:
                    child.ArrangeOverride(new Rectangle(slot.X, slot.Y, slot.Width, desired.Height));
                    remaining = new Rectangle(
                        remaining.X,
                        remaining.Y + usedHeight,
                        remaining.Width,
                        remaining.Height - usedHeight
                    );
                    break;

                case DockPosition.Bottom:
                    child.ArrangeOverride(new Rectangle(slot.X, slot.Bottom - desired.Height, slot.Width, desired.Height));
                    remaining = new Rectangle(remaining.X, remaining.Y, remaining.Width, remaining.Height - usedHeight);
                    break;

                case DockPosition.Left:
                    child.ArrangeOverride(new Rectangle(slot.X, slot.Y, desired.Width, slot.Height));
                    remaining = new Rectangle(
                        remaining.X + usedWidth,
                        remaining.Y,
                        remaining.Width - usedWidth,
                        remaining.Height
                    );
                    break;

                case DockPosition.Right:
                    child.ArrangeOverride(new Rectangle(slot.Right - desired.Width, slot.Y, desired.Width, slot.Height));
                    remaining = new Rectangle(remaining.X, remaining.Y, remaining.Width - usedWidth, remaining.Height);
                    break;

                case DockPosition.Fill:
                    child.ArrangeOverride(slot);
                    break;
            }
        }
    }
}
