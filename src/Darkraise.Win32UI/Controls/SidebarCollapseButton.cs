namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// 32×32 icon button used by <see cref="Sidebar"/> to flip the
/// <see cref="Sidebar.IsCollapsed"/> state. Glyph follows the state — a
/// left-pointing double chevron when expanded (clicking will collapse the
/// rail) and a right-pointing one when collapsed (clicking will expand).
/// </summary>
internal sealed class SidebarCollapseButton : Panel
{
    private readonly Icon _icon;

    // §10: icon buttons activate on Enter (immediate) and Space (key-up).
    protected override bool ActivatesOnEnter => true;
    protected override bool ActivatesOnSpace => true;

    public SidebarCollapseButton()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
        Width = Tokens.Cell;
        Height = Tokens.Cell;
        _icon = new Icon
        {
            Kind = IconKind.ChevronsLeft,
            IconSize = 16,
            IsHitTestVisible = false,
            Color = ThemeColor.Muted,
        };
        Add(_icon);
    }

    /// <summary>The glyph displayed inside the button.</summary>
    public IconKind IconKind
    {
        get => _icon.Kind;
        set => _icon.Kind = value;
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            // Host-relative state steps (§3.1/§6): on the Sidebar host (rung 1) these resolve to
            // the Surface2/Surface3 pair the control used to hardcode.
            Background =
                IsPressed ? Tokens.PressStepFor(HostSurface)
                : IsHovered ? Tokens.HoverStepFor(HostSurface)
                : Color.Transparent,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
            ClipChildren = false,
        };

    public override Size MeasureOverride(Size available) =>
        new(HasExplicitWidth ? AuthoredWidth : Tokens.Cell, HasExplicitHeight ? AuthoredHeight : Tokens.Cell);

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        // Centre the 16-px glyph inside the 32-px footprint.
        const int glyph = 16;
        int x = (bounds.Width - glyph) / 2;
        int y = (bounds.Height - glyph) / 2;
        _icon.ArrangeOverride(new Rectangle(x, y, glyph, glyph));
    }

    // We rely on the inherited Control.Click event — declaring our own would
    // shadow the base, causing base.OnClick()'s invocation to fire the base
    // event (with no subscribers) instead of the handler attached via
    // `button.Click += ...`. Plain `base.OnClick()` is sufficient.

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        InvalidateBoxStyle();
    }
}
