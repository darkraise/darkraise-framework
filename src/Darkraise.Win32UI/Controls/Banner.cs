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

    private SemanticVariant _variant = SemanticVariant.Default;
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

    /// <summary>Show a close (×) button on the right that hides the banner and raises <see cref="Dismissed"/>.</summary>
    public bool Dismissible { get; set; }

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

        int textW = contentArea.Width - (Dismissible ? CloseHit : 0);
        if (!string.IsNullOrEmpty(Text))
            ctx.DrawText(
                Text,
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                fontStyle: 0,
                text,
                contentArea.X,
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

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        return new Layout.Size(HasExplicitWidth ? Width : available.Width, HasExplicitHeight ? Height : 40);
    }
}
