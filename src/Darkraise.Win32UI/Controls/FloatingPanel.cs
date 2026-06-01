namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Draggable floating Card — mirrors the web template's
/// <c>&lt;FloatingPanel&gt;</c>. Renders a header strip the user can
/// drag to move the panel within its parent bounds. The body is the
/// usual <see cref="Card"/>-style surface.
/// </summary>
public class FloatingPanel : Panel
{
    public FloatingPanel()
    {
        Surface = SurfaceLevel.Raised;
        ShowBorder = true;
        CornerRadius = 8;
        Padding = new Padding(0);
        Cursor = CursorType.Hand;
    }

    public string Title { get; set; } = "";

    private bool _dragging;
    private int _dragOffsetX,
        _dragOffsetY;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // 32px header strip with title; below that the children render
        // normally through the Panel's layout pass.
        ctx.FillRectangle(contentArea.X, contentArea.Y, contentArea.Width, 32, Tokens.Surface2);
        if (!string.IsNullOrEmpty(Title))
        {
            ctx.DrawText(
                Title,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: 1,
                Tokens.Foreground,
                contentArea.X + 12,
                contentArea.Y,
                contentArea.Width - 24,
                32,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && y < 32)
        {
            _dragging = true;
            _dragOffsetX = x;
            _dragOffsetY = y;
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
        if (!_dragging || Parent is null)
            return;
        int newX = X + (x - _dragOffsetX);
        int newY = Y + (y - _dragOffsetY);
        X = newX;
        Y = newY;
        Parent.Invalidate();
    }
}
