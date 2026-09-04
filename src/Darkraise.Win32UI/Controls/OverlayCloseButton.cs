namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// The × dismiss affordance shared by <see cref="ModalDialog"/> and <see cref="Drawer"/> — a REAL
/// focusable control. The hand-painted close rects it replaces could not be tabbed to and had no
/// §6 focus treatment (MS-30; modals.md rings the close X individually), while a control rides the
/// central focus-ring pass, the base Enter/Space activation synthesis, and hit-tested hover/cursor
/// for free.
/// </summary>
internal sealed class OverlayCloseButton : Control
{
    private readonly Action _dismiss;

    /// <summary>Drives the dismiss action in headless tests, which have no HWND to press.</summary>
    internal void InvokeForTest() => _dismiss();

    public OverlayCloseButton(Action dismiss)
    {
        _dismiss = dismiss;
        Focusable = true;
        UsesBoxModel = true;
        Cursor = CursorType.Hand;
    }

    /// <summary>Diagonal of the × glyph in px (the stroke box, not the hit rect).</summary>
    public float GlyphSize { get; set; } = 12f;

    protected override bool ActivatesOnEnter => true;
    protected override bool ActivatesOnSpace => true;

    protected internal override void OnClick()
    {
        base.OnClick();
        _dismiss();
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Radius = new CornerRadius(Tokens.RadiusSm),
            Background = IsHovered || IsPressed ? Tokens.SubtleHoverFill : Color.Transparent,
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        var glyph = IsHovered || IsPressed ? Tokens.Foreground : Tokens.ForegroundMuted;
        float cx = area.X + area.Width / 2f;
        float cy = area.Y + area.Height / 2f;
        float g = GlyphSize / 2f;
        ctx.DrawLine(cx - g, cy - g, cx + g, cy + g, glyph, 1.5f);
        ctx.DrawLine(cx - g, cy + g, cx + g, cy - g, glyph, 1.5f);
    }
}
