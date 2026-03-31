namespace Darkraise.Win32UI.Layout;

public enum DockPosition { Top, Bottom, Left, Right, Fill }

public class DockLayout : ILayoutManager
{
    private readonly Dictionary<Controls.Control, DockPosition> _dockPositions = [];

    public void SetDockPosition(Controls.Control control, DockPosition position)
        => _dockPositions[control] = position;

    public DockPosition GetDockPosition(Controls.Control control)
        => _dockPositions.GetValueOrDefault(control, DockPosition.Fill);

    public Size Measure(IReadOnlyList<Controls.Control> children, Size available, Padding padding)
    {
        int usedWidth = padding.Horizontal;
        int usedHeight = padding.Vertical;
        int remainingW = available.Width - padding.Horizontal;
        int remainingH = available.Height - padding.Vertical;

        foreach (var child in children)
        {
            if (!child.Visible) continue;

            var dock = GetDockPosition(child);
            var desired = child.MeasureOverride(new Size(
                Math.Max(remainingW, 0), Math.Max(remainingH, 0)));

            switch (dock)
            {
                case DockPosition.Top:
                case DockPosition.Bottom:
                    usedHeight += desired.Height;
                    remainingH -= desired.Height;
                    usedWidth = Math.Max(usedWidth, desired.Width + padding.Horizontal);
                    break;
                case DockPosition.Left:
                case DockPosition.Right:
                    usedWidth += desired.Width;
                    remainingW -= desired.Width;
                    usedHeight = Math.Max(usedHeight, desired.Height + padding.Vertical);
                    break;
                case DockPosition.Fill:
                    usedWidth = Math.Max(usedWidth, desired.Width + padding.Horizontal);
                    usedHeight = Math.Max(usedHeight, desired.Height + padding.Vertical);
                    break;
            }
        }

        return new Size(usedWidth, usedHeight);
    }

    public void Arrange(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding)
    {
        var remaining = new Rectangle(
            bounds.X + padding.Left,
            bounds.Y + padding.Top,
            bounds.Width - padding.Horizontal,
            bounds.Height - padding.Vertical);

        foreach (var child in children)
        {
            if (!child.Visible) continue;

            var dock = GetDockPosition(child);
            var desired = child.MeasureOverride(new Size(remaining.Width, remaining.Height));

            switch (dock)
            {
                case DockPosition.Top:
                    child.ArrangeOverride(new Rectangle(remaining.X, remaining.Y, remaining.Width, desired.Height));
                    remaining = new Rectangle(remaining.X, remaining.Y + desired.Height, remaining.Width, remaining.Height - desired.Height);
                    break;

                case DockPosition.Bottom:
                    child.ArrangeOverride(new Rectangle(remaining.X, remaining.Bottom - desired.Height, remaining.Width, desired.Height));
                    remaining = new Rectangle(remaining.X, remaining.Y, remaining.Width, remaining.Height - desired.Height);
                    break;

                case DockPosition.Left:
                    child.ArrangeOverride(new Rectangle(remaining.X, remaining.Y, desired.Width, remaining.Height));
                    remaining = new Rectangle(remaining.X + desired.Width, remaining.Y, remaining.Width - desired.Width, remaining.Height);
                    break;

                case DockPosition.Right:
                    child.ArrangeOverride(new Rectangle(remaining.Right - desired.Width, remaining.Y, desired.Width, remaining.Height));
                    remaining = new Rectangle(remaining.X, remaining.Y, remaining.Width - desired.Width, remaining.Height);
                    break;

                case DockPosition.Fill:
                    child.ArrangeOverride(remaining);
                    break;
            }
        }
    }
}
