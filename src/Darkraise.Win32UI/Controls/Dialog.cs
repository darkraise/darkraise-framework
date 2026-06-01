namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Modal overlay with a centered titled card. Mirrors the web template's
/// <c>&lt;Dialog&gt;</c>. Implemented as a topmost visual-node child of
/// the Window so it covers the entire client area with a backdrop tint
/// and a card that grows to fit Content. Dismissible via Escape or by
/// clicking outside the card when <see cref="Dismissible"/> is true.
/// </summary>
/// <remarks>
/// Usage:
/// <code>
/// var dialog = new Dialog { Title = "Confirm" };
/// dialog.Content = View.Label("Delete this item?");
/// window.Add(dialog);
/// dialog.IsOpen = true;
/// </code>
/// Focus trap and tab navigation are intentionally not wired in this
/// first cut — typical Win32UI app shells don't yet have a focus manager
/// that supports tab cycling within a sub-tree. Keyboard interaction is
/// limited to Escape-to-dismiss.
/// </remarks>
public class Dialog : ContainerControl
{
    public Dialog()
    {
        UsesBoxModel = true;
        Visible = false;
        Focusable = true;
    }

    public string Title { get; set; } = "";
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
            if (value)
            {
                // Re-attach to the end of parent's children so we paint on
                // top and HitTestEngine (which walks reverse z-order) routes
                // input to us before anything underneath.
                if (Parent is ContainerControl cc)
                {
                    cc.Remove(this);
                    cc.Add(this);
                }
                // Take keyboard focus so Escape, arrow keys, Enter route to
                // OnKeyDown on the modal subtree, not whatever control was
                // previously focused.
                OwnerWindow?.SetFocus(this);
                Opened?.Invoke();
            }
            else
            {
                Closed?.Invoke();
            }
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

    private Control? _footer;
    public Control? Footer
    {
        get => _footer;
        set
        {
            if (_footer is not null)
                Remove(_footer);
            _footer = value;
            if (value is not null)
                Add(value);
        }
    }

    public event System.Action? Opened;
    public event System.Action? Closed;

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            // Backdrop alpha — translucent black so the underlying UI fades.
            Background = new Color(0, 0, 0, 128),
            ClipChildren = false,
        };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // Draw the centered card. The Content / Footer child controls have
        // already been arranged into their slots by ArrangeOverride below.
        var card = CardRect(contentArea);
        ctx.FillRoundedRect(card.X, card.Y, card.Width, card.Height, Tokens.RadiusLg, Tokens.SurfaceRaised);
        ctx.DrawRoundedRect(card.X, card.Y, card.Width, card.Height, Tokens.RadiusLg, Tokens.Border, 1f);

        if (!string.IsNullOrEmpty(Title))
        {
            ctx.DrawText(
                Title,
                Tokens.FontFamily,
                Tokens.FontSizeLg,
                fontStyle: 1,
                Tokens.Foreground,
                card.X + 20,
                card.Y + 16,
                card.Width - 40,
                24,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        var card = CardRect(new Rectangle(0, 0, bounds.Width, bounds.Height));
        const int titleH = 44;
        const int footerH = 56;
        const int contentPad = 20;

        if (Content is not null)
        {
            Content.IsVisualNode = true;
            Content.ArrangeOverride(
                new Rectangle(
                    card.X + contentPad,
                    card.Y + titleH,
                    card.Width - contentPad * 2,
                    card.Height - titleH - (Footer is not null ? footerH : contentPad)
                )
            );
        }
        if (Footer is not null)
        {
            Footer.IsVisualNode = true;
            Footer.ArrangeOverride(
                new Rectangle(card.X + contentPad, card.Y + card.Height - footerH + 8, card.Width - contentPad * 2, footerH - 16)
            );
        }
    }

    private static Rectangle CardRect(Rectangle bounds)
    {
        int w = System.Math.Min(System.Math.Max(bounds.Width - 80, 320), 560);
        int h = System.Math.Min(System.Math.Max(bounds.Height - 120, 200), 480);
        int x = bounds.X + (bounds.Width - w) / 2;
        int y = bounds.Y + (bounds.Height - h) / 2;
        return new Rectangle(x, y, w, h);
    }

    protected internal override void OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        if (keyCode == 0x1B && Dismissible)
            IsOpen = false; // VK_ESCAPE
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (!Dismissible || button != MouseButton.Left)
            return;
        var card = CardRect(new Rectangle(0, 0, Width, Height));
        if (x < card.X || x >= card.X + card.Width || y < card.Y || y >= card.Y + card.Height)
            IsOpen = false;
    }
}

/// <summary>
/// <see cref="Dialog"/> variant pre-styled for destructive confirmation
/// (e.g. "Delete this item?"). Title renders in the destructive accent and
/// <see cref="Dismissible"/> defaults to <c>true</c> — same dismissal
/// rules as the base Dialog. Body content and the action footer are
/// up to the caller.
/// </summary>
public class AlertDialog : Dialog
{
    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var card = CardRectPublic(contentArea);
        ctx.FillRoundedRect(card.X, card.Y, card.Width, card.Height, Tokens.RadiusLg, Tokens.SurfaceRaised);
        ctx.DrawRoundedRect(card.X, card.Y, card.Width, card.Height, Tokens.RadiusLg, Tokens.Destructive.Base, 2f);

        if (!string.IsNullOrEmpty(Title))
        {
            ctx.DrawText(
                Title,
                Tokens.FontFamily,
                Tokens.FontSizeLg,
                fontStyle: 1,
                Tokens.Destructive.Base,
                card.X + 20,
                card.Y + 16,
                card.Width - 40,
                24,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    // Inherits ArrangeOverride from Dialog. CardRect is private in the base
    // so re-compute the same math here.
    private static Rectangle CardRectPublic(Rectangle bounds)
    {
        int w = System.Math.Min(System.Math.Max(bounds.Width - 80, 320), 560);
        int h = System.Math.Min(System.Math.Max(bounds.Height - 120, 200), 480);
        int x = bounds.X + (bounds.Width - w) / 2;
        int y = bounds.Y + (bounds.Height - h) / 2;
        return new Rectangle(x, y, w, h);
    }
}
