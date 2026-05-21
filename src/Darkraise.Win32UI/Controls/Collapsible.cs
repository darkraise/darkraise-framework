namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Single show/hide pane with a clickable header — mirrors the web
/// template's <c>&lt;Collapsible&gt;</c>. When IsOpen is false the
/// Content child is hidden via <see cref="Control.Visible"/>; transition
/// animation is not yet wired (see remarks).
/// </summary>
/// <remarks>
/// The web template animates the height of the content via CSS
/// keyframes (<c>data-state="open|closed"</c>). A similar height-tween
/// in Win32UI needs the TransitionEngine to run on layout-driven props,
/// which lands as a Phase 5 enhancement. Today open/close is instant.
/// </remarks>
public class Collapsible : Panel
{
    public Collapsible()
    {
        Padding = new Padding(0);
        Layout = new StackLayout(Orientation.Vertical, 0);
    }

    public string Title { get; set; } = "";

    private bool _isOpen = true;
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value) return;
            _isOpen = value;
            if (Content is not null) Content.Visible = value;
            Invalidate();
        }
    }

    private Control? _content;
    public Control? Content
    {
        get => _content;
        set
        {
            if (_content is not null) Remove(_content);
            _content = value;
            if (value is not null)
            {
                value.Visible = _isOpen;
                Add(value);
            }
        }
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // Header strip with title + chevron indicator. Children paint
        // below this 32px reservation; PerformLayout offsets them.
        if (string.IsNullOrEmpty(Title)) return;
        ctx.DrawText(Title, Tokens.FontFamily, Tokens.FontSizeMd, fontStyle: 1, Tokens.Foreground,
            contentArea.X, contentArea.Y, contentArea.Width - 20, 24, hAlign: 0, vAlign: 1);
        // Tiny "chevron": triangle pointing right (closed) or down (open).
        var arrow = _isOpen ? "▾" : "▸";
        ctx.DrawText(arrow, Tokens.FontFamily, Tokens.FontSizeMd, fontStyle: 0, Tokens.ForegroundMuted,
            contentArea.X + contentArea.Width - 20, contentArea.Y, 16, 24, hAlign: 2, vAlign: 1);
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left) return;
        // Click in the header strip (top 32px) toggles open/closed.
        if (y < 32) IsOpen = !_isOpen;
    }
}
