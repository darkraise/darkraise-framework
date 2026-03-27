namespace Darkraise.Win32UI.Layout;

public enum DockPosition { Top, Bottom, Left, Right, Fill }

public class DockLayout : ILayoutManager
{
    private static readonly Dictionary<Controls.Control, DockPosition> _dockPositions = [];

    public static void SetDockPosition(Controls.Control control, DockPosition position)
        => _dockPositions[control] = position;

    public static DockPosition GetDockPosition(Controls.Control control)
        => _dockPositions.GetValueOrDefault(control, DockPosition.Fill);

    public Size Measure(IReadOnlyList<Controls.Control> children, Size available, Padding padding)
    {
        return available;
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
