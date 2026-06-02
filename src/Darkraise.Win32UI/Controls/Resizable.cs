namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Two-pane split with a draggable divider — mirrors the web template's
/// <c>&lt;Resizable&gt;</c>. The pane sizes are stored as a 0..1 fraction
/// <see cref="LeftFraction"/>; dragging the centre handle adjusts it.
/// </summary>
public class Resizable : ContainerControl
{
    public Resizable()
    {
        UsesBoxModel = true;
    }

    private const int HandleWidth = 6;
    public Orientation Orientation { get; set; } = Orientation.Horizontal;
    public float LeftFraction { get; set; } = 0.5f;

    private Control? _left;
    public Control? Left
    {
        get => _left;
        set
        {
            if (_left is not null)
                Remove(_left);
            _left = value;
            if (value is not null)
                Add(value);
        }
    }

    private Control? _right;
    public Control? Right
    {
        get => _right;
        set
        {
            if (_right is not null)
                Remove(_right);
            _right = value;
            if (value is not null)
                Add(value);
        }
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (Orientation == Orientation.Horizontal)
        {
            int splitX = (int)(bounds.Width * LeftFraction);
            if (Left is not null)
            {
                Left.IsVisualNode = true;
                Left.ArrangeOverride(new Rectangle(0, 0, splitX - HandleWidth / 2, bounds.Height));
            }
            if (Right is not null)
            {
                Right.IsVisualNode = true;
                Right.ArrangeOverride(
                    new Rectangle(splitX + HandleWidth / 2, 0, bounds.Width - splitX - HandleWidth / 2, bounds.Height)
                );
            }
        }
        else
        {
            int splitY = (int)(bounds.Height * LeftFraction);
            if (Left is not null)
            {
                Left.IsVisualNode = true;
                Left.ArrangeOverride(new Rectangle(0, 0, bounds.Width, splitY - HandleWidth / 2));
            }
            if (Right is not null)
            {
                Right.IsVisualNode = true;
                Right.ArrangeOverride(
                    new Rectangle(0, splitY + HandleWidth / 2, bounds.Width, bounds.Height - splitY - HandleWidth / 2)
                );
            }
        }
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // Paint the divider handle.
        if (Orientation == Orientation.Horizontal)
        {
            int splitX = (int)(contentArea.Width * LeftFraction);
            ctx.FillRectangle(splitX - HandleWidth / 2, 0, HandleWidth, contentArea.Height, Tokens.Border);
        }
        else
        {
            int splitY = (int)(contentArea.Height * LeftFraction);
            ctx.FillRectangle(0, splitY - HandleWidth / 2, contentArea.Width, HandleWidth, Tokens.Border);
        }
    }

    private bool _dragging;

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;
        if (Orientation == Orientation.Horizontal)
        {
            int splitX = (int)(Width * LeftFraction);
            if (System.Math.Abs(x - splitX) <= HandleWidth)
                _dragging = true;
        }
        else
        {
            int splitY = (int)(Height * LeftFraction);
            if (System.Math.Abs(y - splitY) <= HandleWidth)
                _dragging = true;
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        _dragging = false;
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        bool overHandle =
            Orientation == Orientation.Horizontal
                ? System.Math.Abs(x - (int)(Width * LeftFraction)) <= HandleWidth
                : System.Math.Abs(y - (int)(Height * LeftFraction)) <= HandleWidth;
        Cursor =
            overHandle || _dragging
                ? Orientation == Orientation.Horizontal
                    ? CursorType.SizeWE
                    : CursorType.SizeNS
                : CursorType.Arrow;
        if (!_dragging)
            return;
        if (Orientation == Orientation.Horizontal)
            LeftFraction = System.Math.Clamp((float)x / Width, 0.1f, 0.9f);
        else
            LeftFraction = System.Math.Clamp((float)y / Height, 0.1f, 0.9f);
        if (IsVisualNode)
            PerformLayout();
        Invalidate();
    }
}
