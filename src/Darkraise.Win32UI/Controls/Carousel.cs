namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Single-pane slideshow with prev / next buttons — mirrors the web
/// template's <c>&lt;Carousel&gt;</c>. Each child is a slide; only one
/// is visible at a time. ActiveIndex selects which one.
/// </summary>
public class Carousel : ContainerControl
{
    public Carousel()
    {
        UsesBoxModel = true;
    }

    private int _activeIndex;
    public int ActiveIndex
    {
        get => _activeIndex;
        set
        {
            _activeIndex = System.Math.Clamp(value, 0, System.Math.Max(Children.Count - 1, 0));
            for (int i = 0; i < Children.Count; i++)
                Children[i].Visible = i == _activeIndex;
            Invalidate();
        }
    }

    public void Next() => ActiveIndex = (ActiveIndex + 1) % System.Math.Max(Children.Count, 1);

    public void Prev() => ActiveIndex = (ActiveIndex - 1 + Children.Count) % System.Math.Max(Children.Count, 1);

    protected override BoxStyle ComputeBoxStyle() => new() { ClipChildren = true };

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        for (int i = 0; i < Children.Count; i++)
        {
            Children[i].IsVisualNode = true;
            Children[i].Visible = i == _activeIndex;
            Children[i].ArrangeOverride(new Rectangle(0, 0, bounds.Width, bounds.Height));
        }
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // Dot indicators at the bottom — one per slide, primary fill for active.
        const int dotSize = 8;
        const int gap = 4;
        int count = Children.Count;
        int totalW = count * dotSize + (count - 1) * gap;
        int startX = contentArea.X + (contentArea.Width - totalW) / 2;
        int dotY = contentArea.Y + contentArea.Height - 16;
        for (int i = 0; i < count; i++)
        {
            int dx = startX + i * (dotSize + gap);
            var color = i == _activeIndex ? Tokens.Primary.Base : Tokens.Surface3;
            ctx.FillEllipse(dx, dotY, dotSize, dotSize, color);
        }
    }
}
