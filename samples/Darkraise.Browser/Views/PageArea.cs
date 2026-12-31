using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Browser.Views;

/// <summary>
/// The place of the page: one thing fills it, the line of a load lies on its upper edge, and the address of the link under the
/// pointer in its lower corner.
/// </summary>
internal sealed class PageArea : Panel
{
    private readonly Label _link = View.Label("").FontSize(FontSize.Small).Build();
    private readonly Panel _bubble;

    public PageArea()
    {
        Surface = SurfaceLevel.Base;
        Progress = new ProgressBar
        {
            Max = 1,
            Height = 3,
            PaintOnTop = true,
            IsHitTestVisible = false,
            Visible = false,
            AutomationName = "Loading",
        };
        _bubble = new Panel
        {
            Surface = SurfaceLevel.Overlay,
            ShowBorder = true,
            Padding = new(8, 4, 8, 4),
            PaintOnTop = true,
            IsHitTestVisible = false,
            Visible = false,
        };
        _bubble.Add(_link);
        Layout = new AreaLayout(this);
        Add(Progress);
        Add(_bubble);
    }

    internal ProgressBar Progress { get; }

    /// <summary>The address of the link under the pointer, safe to show; empty for none.</summary>
    public string Link
    {
        get => _bubble.Visible ? _link.Text : "";
        set
        {
            if (Link == value)
                return;
            _link.Text = value;
            _bubble.Visible = value.Length > 0;
            PerformLayout();
            Invalidate();
        }
    }

    private sealed class AreaLayout(PageArea area) : ILayoutManager
    {
        public Size Measure(IReadOnlyList<Control> children, Size available, Padding padding) => available;

        public void Arrange(IReadOnlyList<Control> children, Rectangle bounds, Padding padding)
        {
            foreach (Control child in children)
            {
                if (child == area.Progress)
                {
                    child.ArrangeOverride(new Rectangle(bounds.X, bounds.Y, bounds.Width, 3));
                }
                else if (child == area._bubble)
                {
                    Size size = child.Measure(new Size(Math.Max(0, bounds.Width * 2 / 3), bounds.Height));
                    int width = Math.Min(size.Width, bounds.Width * 2 / 3);
                    child.ArrangeOverride(new Rectangle(bounds.X, bounds.Y + bounds.Height - size.Height, width, size.Height));
                }
                else
                {
                    // A page behind another one is laid out at its real size too, or it would run its scripts without one.
                    child.ArrangeOverride(bounds);
                }
            }
        }
    }
}
