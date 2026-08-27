namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Icon-button that opens a popover containing a <see cref="ThemeSettings"/>
/// panel. Mirrors the web template's <c>ThemeSwitcher</c> — a palette icon
/// in the topbar that drops down the full axis form. The settings body is
/// a separate, reusable <see cref="ThemeSettings"/> control so it can also
/// be hosted in a Dialog or embedded directly in a settings page without
/// re-implementing the axis wiring.
/// </summary>
public class ThemeSwitcher : ContainerControl
{
    public ThemeSwitcher()
    {
        UsesBoxModel = true;
        Cursor = CursorType.Hand;
        Focusable = true;

        // Glyph painted as a hit-test-transparent child so click/hover route
        // to the parent ThemeSwitcher consistently (same pattern as NavRow).
        _icon = new Icon
        {
            Kind = IconKind.Palette,
            IconSize = 18,
            Color = ThemeColor.Default,
            IsHitTestVisible = false,
        };
        Add(_icon);

        // Reusable settings form. A semantic size fixes the width so the form doesn't stretch
        // with the trigger's container. No OnOverlay opt-in needed: the form is the Popover's
        // Content, so its host resolves Overlay through the parent chain (host-surface seam).
        _settings = new ThemeSettings { Size = ThemeSettingsSize.Lg };
        _popover = new Popover
        {
            Target = this,
            Content = _settings,
            Placement = PopoverPlacement.BottomEnd,
            ContentPadding = Popover.NoContentPadding,
            DismissOnTriggerClick = true,
            // Auto-size to the settings form, bounded so it never runs off-screen.
            MaxWidth = 480,
            MaxHeight = 560,
        };
        // MS-26: the fill holds while the popover is open (window-shell.md "Pressed / open"),
        // so open/close transitions must restyle the trigger.
        _popover.Opened += () => InvalidateBoxStyle(animate: false);
        _popover.Closed += () => InvalidateBoxStyle(animate: false);

        // window-shell.md: icon-only chrome carries a tooltip naming the result.
        _tooltip = new Tooltip { Target = this, Text = "Appearance" };
    }

    // MS-26/§10: Enter/Space open the popover — the base synthesis fires OnClick, which the
    // Popover's trigger-click hook (Target.Click) already listens to.
    protected override bool ActivatesOnEnter => true;
    protected override bool ActivatesOnSpace => true;

    private readonly Icon _icon;
    private readonly ThemeSettings _settings;
    private readonly Popover _popover;
    private readonly Tooltip _tooltip;

    /// <summary>The inner settings panel — useful for callers that want to
    /// customise visibility (e.g. hide axes) before the popover opens.</summary>
    public ThemeSettings Settings => _settings;

    internal Popover PopoverForTest => _popover;
    internal Tooltip TooltipForTest => _tooltip;

    public override Size MeasureOverride(Size available) =>
        new(HasExplicitWidth ? AuthoredWidth : 32, HasExplicitHeight ? AuthoredHeight : 32);

    public override void ArrangeOverride(Rectangle bounds)
    {
        // Cap to the natural 32x32 (or explicit size) so a stretching parent can't spread
        // the icon button into a wide hover surface, and centre it within the allocated
        // bounds so it sits vertically centred in a taller host (e.g. a title-bar strip).
        int w = HasExplicitWidth ? Width : 32;
        int h = HasExplicitHeight ? Height : 32;
        int cw = Math.Min(bounds.Width, w);
        int ch = Math.Min(bounds.Height, h);
        int by = bounds.Y + Math.Max(0, (bounds.Height - ch) / 2);
        var capped = new Rectangle(bounds.X, by, cw, ch);
        base.ArrangeOverride(capped);
        _icon.IsVisualNode = true;
        // Centre the 18-px icon glyph inside our footprint.
        int iconSize = (int)_icon.IconSize;
        int x = (capped.Width - iconSize) / 2;
        int y = (capped.Height - iconSize) / 2;
        _icon.ArrangeOverride(new Rectangle(x, y, iconSize, iconSize));
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        // Host-relative hover step (§3.1/§6) — on a Surface2 caption this resolves to the
        // Surface3 the control used to hardcode. window-shell.md: pressed and open HOLD the
        // hover fill (no further step for this trigger). The rest state is the SAME color at
        // alpha 0 so the fade animates alpha only — fading from Color.Transparent (RGB 0,0,0)
        // tinted the button dark mid-transition.
        var fill = Tokens.HoverStepFor(HostSurface);
        return new()
        {
            Background = IsHovered || IsPressed || _popover.IsOpen ? fill : fill.WithAlpha(0),
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
            ClipChildren = false,
        };
    }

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

    protected override void OnDisposing()
    {
        // Popover disposal only detaches its Content, so dispose the settings
        // explicitly — its OnDisposing unhooks the ThemeManager.TokensChanged
        // subscription that would otherwise pin it for the app lifetime.
        _tooltip.Dispose();
        _popover.Dispose();
        _settings.Dispose();
        base.OnDisposing();
    }
}
