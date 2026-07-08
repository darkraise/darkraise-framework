namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Full-width inline status row — mirrors the web template's <c>&lt;Banner&gt;</c>:
/// rounded, with a variant-coloured 1px border, a subtle tinted background, and
/// colour-matched text. Supports the shared <see cref="SemanticVariant"/> set and
/// an optional <see cref="Dismissible"/> close button.
/// </summary>
public class Banner : Panel
{
    private const int CloseHit = 26;
    private const int CloseGlyph = 11;
    private const int IconGlyph = 16;
    private const int IconTextGap = 10;
    private const int ActionGap = 10;
    private const int ActionVMargin = 4;

    private SemanticVariant _variant = SemanticVariant.Default;
    private IconKind? _icon;
    private Control? _action;
    private int _actionWidth;
    private bool _dismissible;
    private bool _closeHover;

    public Banner()
    {
        Padding = new Padding(16, 10);
    }

    public SemanticVariant Variant
    {
        get => _variant;
        set
        {
            _variant = value;
            InvalidateBoxStyle();
        }
    }

    public string Text { get; set; } = "";

    /// <summary>Optional leading icon rendered before the text, colour-matched to the variant.</summary>
    public IconKind? Icon
    {
        get => _icon;
        set
        {
            if (_icon == value)
                return;
            _icon = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Optional trailing action control (e.g. a <see cref="Button"/>, or any custom control), rendered at
    /// the right edge — before the close button when <see cref="Dismissible"/> is also set. Its clicks route
    /// through the normal input pipeline. Reassigning or clearing this disposes the previous control.
    /// </summary>
    public Control? Action
    {
        get => _action;
        set
        {
            if (ReferenceEquals(_action, value))
                return;
            if (_action is { } old)
            {
                _action = null;
                Remove(old);
            }
            _action = value;
            if (value is not null)
                Add(value);
            RequestHostLayout();
        }
    }

    /// <summary>Show a close (×) button on the right that hides the banner and raises <see cref="Dismissed"/>.</summary>
    public bool Dismissible
    {
        get => _dismissible;
        set
        {
            if (_dismissible == value)
                return;
            _dismissible = value;
            RequestHostLayout(); // the close button changes where the action is arranged
            Invalidate();
        }
    }

    public event System.Action? Dismissed;

    protected override BoxStyle ComputeBoxStyle()
    {
        var (bg, border, _) = VariantColors();
        return new BoxStyle
        {
            Background = bg,
            BorderColor = border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
        };
    }

    // (tint background, border, text) per variant — derived from the live token
    // colour set so Accent tracks a custom accent and stays consistent with
    // Alert/Dialog. Default is neutral. The background is a subtle tint of the
    // surface toward the variant colour; the text is a readable shade of it.
    private (Color Background, Color Border, Color Text) VariantColors()
    {
        bool dark = ThemeManager.Theme == AppTheme.Dark;
        if (_variant.Colors(Tokens) is not { } set)
            return (Tokens.Surface1, Tokens.Border, Tokens.Foreground);

        var c = set.Base;
        var bg = Color.Lerp(Tokens.Surface1, c, dark ? 0.18f : 0.10f);
        var text = Color.Lerp(c, dark ? new Color(255, 255, 255) : new Color(0, 0, 0), dark ? 0.35f : 0.30f);
        return (bg, c, text);
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var (_, _, text) = VariantColors();

        int lead = 0;
        if (_icon is { } icon)
        {
            lead = IconGlyph + IconTextGap;
            float iconY = contentArea.Y + (contentArea.Height - IconGlyph) / 2f;
            IconPainter.Stroke(ctx, icon, contentArea.X, iconY, IconGlyph, text);
        }

        int actionReserve = _action is not null ? _actionWidth + ActionGap : 0;
        int textW = contentArea.Width - lead - actionReserve - (Dismissible ? CloseHit : 0);
        if (!string.IsNullOrEmpty(Text))
            ctx.DrawText(
                Text,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: 0,
                text,
                contentArea.X + lead,
                contentArea.Y,
                System.Math.Max(textW, 0),
                contentArea.Height,
                hAlign: 0,
                vAlign: 1
            );

        if (Dismissible)
            PaintClose(ctx, CloseRect(), text);
    }

    private void PaintClose(IDrawingContext ctx, Rectangle r, Color glyph)
    {
        if (_closeHover)
        {
            var fg = Tokens.Foreground;
            ctx.FillRoundedRect(r.X, r.Y, r.Width, r.Height, 6f, new Color(fg.R, fg.G, fg.B, 26));
        }
        float cx = r.X + r.Width / 2f;
        float cy = r.Y + r.Height / 2f;
        float g = CloseGlyph / 2f;
        ctx.DrawLine(cx - g, cy - g, cx + g, cy + g, glyph, 1.5f);
        ctx.DrawLine(cx - g, cy + g, cx + g, cy - g, glyph, 1.5f);
    }

    private Rectangle CloseRect() => new(Width - CloseHit - 8, (Height - CloseHit) / 2, CloseHit, CloseHit);

    private static bool Contains(Rectangle r, int x, int y) => x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        bool over = Dismissible && Contains(CloseRect(), x, y);
        Cursor = over ? CursorType.Hand : CursorType.Arrow;
        if (over != _closeHover)
        {
            _closeHover = over;
            Invalidate();
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_closeHover)
        {
            _closeHover = false;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && Dismissible && Contains(CloseRect(), x, y))
        {
            _closeHover = false;
            Visible = false;
            Dismissed?.Invoke();
        }
    }

    // Position the trailing action (if any) at the right edge, vertically centred, to the left of the
    // close button when the banner is also dismissible. The self-painted text/icon and close glyph are
    // laid out in OnPaintContent; only the hosted action control needs arranging here.
    public override void PerformLayout()
    {
        _actionWidth = 0;
        if (_action is not { } action || Width <= 0 || Height <= 0)
            return;

        // The action's right edge; when dismissible it must clear the close (×) button.
        int actionRight = Dismissible ? Width - CloseHit - 8 - ActionGap : Width - Padding.Right;
        // Cap the width so the action never starves the text (half the row) nor overruns its own right
        // edge into the close button / left padding on a narrow banner.
        int maxWidth = System.Math.Min(Width / 2, System.Math.Max(0, actionRight));

        var sz = action.MeasureOverride(new Layout.Size(Width, Height));
        int aw = System.Math.Min(sz.Width, maxWidth);
        int ah = System.Math.Min(sz.Height, Height);
        _actionWidth = aw;

        int ax = System.Math.Max(0, actionRight - aw);
        int ay = (Height - ah) / 2;
        action.ArrangeOverride(new Rectangle(ax, ay, aw, ah));
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        int width = HasExplicitWidth ? Width : available.Width;
        if (HasExplicitHeight)
            return new Layout.Size(width, Height);

        int height = 40;
        if (_action is { } action)
        {
            int actionHeight = action.MeasureOverride(new Layout.Size(width, available.Height)).Height + 2 * ActionVMargin;
            height = System.Math.Max(height, actionHeight);
        }
        return new Layout.Size(width, height);
    }
}
