namespace Darkraise.Win32UIShowcase.Settings.Controls;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Selectable theme-mode card with a miniature window preview (spec §8.1 — SegmentedControl
/// cannot host custom segment content, so this is app-local). The preview paints a fixed
/// per-mode palette (spec §7: light tile = light constants, dark tile = dark constants,
/// System = split) and deliberately does not track live tokens — except the accent chip and
/// rail dot, which read <c>Tokens.Primary</c> so the preview follows the chosen accent.
/// Panel-based so the box pipeline (selection fill, hover steps, focus ring) applies —
/// a raw Control never routes its ComputeBoxStyle through the renderer.
/// </summary>
public sealed class ThemeModeTile : Panel
{
    private const int TileHeight = 84;
    private const int PreviewHeight = 46;

    // Fixed miniature palettes (sanctioned literals per spec §7 — decorative scrim, not themed UI).
    private readonly record struct PreviewPalette(Color Window, Color Header, Color Rail, Color Line, Color Edge);

    private static readonly PreviewPalette LightPalette = new(
        Window: new Color(0xFF, 0xFF, 0xFF),
        Header: new Color(0xF4, 0xF4, 0xF5),
        Rail: new Color(0xEF, 0xEF, 0xF1),
        Line: new Color(0x71, 0x71, 0x7A, 0x66),
        Edge: new Color(0xD4, 0xD4, 0xD8)
    );

    private static readonly PreviewPalette DarkPalette = new(
        Window: new Color(0x1C, 0x1C, 0x1F),
        Header: new Color(0x27, 0x27, 0x2B),
        Rail: new Color(0x22, 0x22, 0x26),
        Line: new Color(0xA1, 0xA1, 0xAA, 0x66),
        Edge: new Color(0x3F, 0x3F, 0x46)
    );

    private readonly string _label;
    private bool _isSelected;

    public ThemeModeTile(ThemeMode mode, string label)
    {
        Mode = mode;
        _label = label;
        Focusable = true;
        Cursor = CursorType.Hand;
    }

    public ThemeMode Mode { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
                return;
            _isSelected = value;
            InvalidateBoxStyle();
            Invalidate();
        }
    }

    protected override bool ActivatesOnEnter => true;
    protected override bool ActivatesOnSpace => true;

    protected override BoxStyle ComputeBoxStyle()
    {
        Color bg;
        if (_isSelected)
            bg = Tokens.SelectionFill;
        else if (IsPressed)
            bg = Tokens.PressStepFor(HostSurface);
        else if (IsHovered)
            bg = Tokens.HoverStepFor(HostSurface);
        else
            bg = Color.Transparent;

        return new BoxStyle
        {
            Background = bg,
            BorderColor = _isSelected ? Tokens.Primary.Base : Tokens.BorderSubtle,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };
    }

    public override Size MeasureOverride(Size available)
    {
        int width =
            HasExplicitWidth ? Width
            : available.Width < int.MaxValue / 2 ? available.Width
            : 150;
        return new(width, TileHeight);
    }

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        const int inset = 8;
        float px = inset;
        float py = inset;
        float pw = Width - inset * 2;
        float ph = PreviewHeight;

        if (Mode == ThemeMode.System)
        {
            // Split preview: light left half, dark right half.
            float half = pw / 2f;
            PaintPreview(ctx, px, py, half, ph, LightPalette);
            PaintPreview(ctx, px + half, py, pw - half, ph, DarkPalette, railAndChip: false);
        }
        else
        {
            PaintPreview(ctx, px, py, pw, ph, Mode == ThemeMode.Light ? LightPalette : DarkPalette);
        }

        ctx.DrawRoundedRect(px, py, pw, ph, new CornerRadius(4), (Mode == ThemeMode.Dark ? DarkPalette : LightPalette).Edge, 1f);

        if (_isSelected)
            PaintCheck(ctx, px + pw - 9, py + 9);

        ctx.DrawText(
            _label,
            Tokens.FontFamily,
            Tokens.FontSizeSmall,
            fontStyle: _isSelected ? 1 : 0,
            _isSelected ? Tokens.Foreground : Tokens.ForegroundMuted,
            0,
            py + ph,
            Width,
            Height - py - ph,
            hAlign: 1,
            vAlign: 1
        );
    }

    private void PaintPreview(IDrawingContext ctx, float x, float y, float w, float h, PreviewPalette p, bool railAndChip = true)
    {
        ctx.FillRoundedRect(x, y, w, h, new CornerRadius(4), p.Window);
        ctx.FillRectangle(x + 1, y + 1, w - 2, 6, p.Header);

        if (railAndChip)
        {
            float railW = 11;
            ctx.FillRectangle(x + 1, y + 7, railW, h - 8, p.Rail);
            ctx.FillEllipse(x + 4, y + 11, 4, 4, Tokens.Primary.Base);

            float cx = x + railW + 6;
            float lineW = w - railW - 12;
            ctx.FillRoundedRect(cx, y + 13, lineW * 0.7f, 3, new CornerRadius(1.5f), p.Line);
            ctx.FillRoundedRect(cx, y + 20, lineW, 3, new CornerRadius(1.5f), p.Line);
            ctx.FillRoundedRect(cx, y + 27, lineW * 0.85f, 3, new CornerRadius(1.5f), p.Line);
            ctx.FillRoundedRect(cx, y + 34, 16, 6, new CornerRadius(3), Tokens.Primary.Base);
        }
    }

    private void PaintCheck(IDrawingContext ctx, float cx, float cy)
    {
        const float r = 7f;
        ctx.FillEllipse(cx - r, cy - r, r * 2, r * 2, Tokens.Primary.Base);
        var ink = Tokens.Primary.Foreground;
        ctx.DrawLine(cx - 3.2f, cy + 0.2f, cx - 1f, cy + 2.6f, ink, 1.6f);
        ctx.DrawLine(cx - 1f, cy + 2.6f, cx + 3.4f, cy - 2.4f, ink, 1.6f);
    }

    protected override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected override void OnMouseLeave()
    {
        base.OnMouseLeave();
        InvalidateBoxStyle();
    }
}
