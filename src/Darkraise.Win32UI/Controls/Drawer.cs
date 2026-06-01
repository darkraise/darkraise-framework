namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Side-anchored sliding panel — mirrors the web template's
/// <c>&lt;Drawer&gt;</c>. Renders a panel anchored to an edge of the
/// parent (left / right / top / bottom) with a translucent backdrop
/// overlay behind. Often used for narrow form sheets or filter panels.
/// </summary>
public class Drawer : ContainerControl
{
    public enum DrawerSide
    {
        Left,
        Right,
        Top,
        Bottom,
    }

    public Drawer()
    {
        UsesBoxModel = true;
        Visible = false;
    }

    public DrawerSide Side { get; set; } = DrawerSide.Right;
    public int Extent { get; set; } = 360;
    public bool Dismissible { get; set; } = true;

    private bool _isOpen;
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value)
                return;
            _isOpen = value;
            Visible = value;
            Invalidate();
        }
    }

    private Control? _content;
    public Control? Content
    {
        get => _content;
        set
        {
            if (_content is not null)
                Remove(_content);
            _content = value;
            if (value is not null)
                Add(value);
        }
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            // Full-window backdrop with translucent tint.
            Background = new Color(0, 0, 0, 96),
            ClipChildren = false,
        };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var sheet = SheetRect(contentArea);
        ctx.FillRectangle(sheet.X, sheet.Y, sheet.Width, sheet.Height, Tokens.SurfaceRaised);
        // Edge stroke
        ctx.DrawRectangle(sheet.X, sheet.Y, sheet.Width, sheet.Height, Tokens.Border, 1f);
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (Content is not null)
        {
            Content.IsVisualNode = true;
            var sheet = SheetRect(new Rectangle(0, 0, bounds.Width, bounds.Height));
            Content.ArrangeOverride(new Rectangle(sheet.X + 16, sheet.Y + 16, sheet.Width - 32, sheet.Height - 32));
        }
    }

    private Rectangle SheetRect(Rectangle bounds) =>
        Side switch
        {
            DrawerSide.Right => new Rectangle(bounds.Width - Extent, 0, Extent, bounds.Height),
            DrawerSide.Left => new Rectangle(0, 0, Extent, bounds.Height),
            DrawerSide.Top => new Rectangle(0, 0, bounds.Width, Extent),
            DrawerSide.Bottom => new Rectangle(0, bounds.Height - Extent, bounds.Width, Extent),
            _ => new Rectangle(bounds.Width - Extent, 0, Extent, bounds.Height),
        };

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (!Dismissible || button != MouseButton.Left)
            return;
        var sheet = SheetRect(new Rectangle(0, 0, Width, Height));
        if (x < sheet.X || x >= sheet.X + sheet.Width || y < sheet.Y || y >= sheet.Y + sheet.Height)
            IsOpen = false;
    }
}

/// <summary>
/// <see cref="Drawer"/> variant that anchors to the bottom edge by
/// default — equivalent of the web template's <c>&lt;Sheet&gt;</c>
/// modal-sheet pattern.
/// </summary>
public class Sheet : Drawer
{
    public Sheet()
    {
        Side = DrawerSide.Bottom;
        Extent = 480;
    }
}
