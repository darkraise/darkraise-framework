namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Surface level for dynamic theme-aware backgrounds.
/// </summary>
/// <remarks>
/// Prefer the role-named values (Base, Raised, Overlay, Sunken, Sidebar, Header)
/// over the numeric Surface1/2/3. Roles render correctly in both light and dark
/// without consumer-side mode checks; numeric tiers remain for component-internal
/// state (hover, press, alternating rows). <see cref="Background"/> is kept as a
/// synonym for <see cref="Base"/> for backwards compatibility.
/// </remarks>
public enum SurfaceLevel
{
    None,
    Background,
    Surface1,
    Surface2,
    Surface3,
    Base,
    Raised,
    Overlay,
    Sunken,
    Sidebar,
    Header,
}

public class Panel : ContainerControl
{
    public Panel()
    {
        UsesBoxModel = true;
    }

    /// <summary>
    /// Explicit static background color. Takes precedence over SurfaceLevel.
    /// Note: does NOT update when theme changes — use SurfaceLevel for dynamic theming.
    /// </summary>
    public Color? BackgroundColor { get; set; }

    /// <summary>
    /// Dynamic theme-aware background. Reads from ThemeTokens on each paint.
    /// Set to Surface1 for card-like panels. Default: None (transparent/inherited).
    /// </summary>
    public SurfaceLevel Surface { get; set; } = SurfaceLevel.None;

    public Color? BorderColor { get; set; }

    /// <summary>
    /// When true, uses Tokens.Border dynamically (theme-aware).
    /// </summary>
    public bool ShowBorder { get; set; }

    public int CornerRadius { get; set; }

    public override Color GetPaintedBackground()
    {
        if (BackgroundColor.HasValue)
            return BackgroundColor.Value;

        return Surface switch
        {
            SurfaceLevel.Background => Tokens.SurfaceBase,
            SurfaceLevel.Surface1 => Tokens.Surface1,
            SurfaceLevel.Surface2 => Tokens.Surface2,
            SurfaceLevel.Surface3 => Tokens.Surface3,
            SurfaceLevel.Base => Tokens.SurfaceBase,
            SurfaceLevel.Raised => Tokens.SurfaceRaised,
            SurfaceLevel.Overlay => Tokens.SurfaceOverlay,
            SurfaceLevel.Sunken => Tokens.SurfaceSunken,
            SurfaceLevel.Sidebar => Tokens.SurfaceSidebar,
            SurfaceLevel.Header => Tokens.SurfaceHeader,
            _ => GetInheritedBackground(),
        };
    }

    private Color? GetEffectiveBorder() => BorderColor ?? (ShowBorder ? Tokens.Border : null);

    protected Padding GetEffectivePadding() => Padding;

    protected override BoxStyle ComputeBoxStyle()
    {
        var hasBg = BackgroundColor.HasValue || Surface != SurfaceLevel.None;
        var bg = hasBg ? GetPaintedBackground() : (Color?)null;
        var border = GetEffectiveBorder();
        return new BoxStyle
        {
            Background = bg,
            BorderColor = border,
            BorderWidth = border.HasValue ? 1f : 0f,
            Radius = new CornerRadius(CornerRadius),
            // CSS overflow:visible — a layout/surface panel must NOT clip its
            // children, otherwise an elevated child's drop shadow (which extends
            // outside the child's box) is clipped away by the parent and never
            // renders. Controls that genuinely need to clip content (ScrollViewer,
            // DataGrid, Calendar, Carousel, Marquee, dropdowns) opt in explicitly.
            ClipChildren = ClipsContent,
        };
    }

    /// <summary>
    /// Whether this panel clips its children to its content box (CSS
    /// <c>overflow: hidden</c>). Defaults to <c>false</c> (<c>overflow: visible</c>)
    /// so child drop shadows / elevation escape the panel. Surface panels that
    /// must keep edge-to-edge content within rounded corners override this.
    /// </summary>
    protected virtual bool ClipsContent => false;

    protected internal override void OnThemeChanged()
    {
        InvalidateBoxStyle();
    }

    public override Size MeasureOverride(Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(Width, Height);

        var ep = GetEffectivePadding();

        // When a dimension is fixed, measure children against THAT size, not the
        // larger size the parent offered — otherwise a wrapping child measures its
        // height at the wrong width and the panel reports a too-short height.
        int widthBudget = HasExplicitWidth ? Width : Math.Max(available.Width, 0);
        int heightBudget = HasExplicitHeight ? Height : Math.Max(available.Height, 0);
        var clampedAvailable = new Size(widthBudget, heightBudget);

        if (Layout is not null)
        {
            var measured = Layout.Measure(Children, clampedAvailable, ep);
            return new Size(HasExplicitWidth ? Width : measured.Width, HasExplicitHeight ? Height : measured.Height);
        }

        // No layout — measure children with constrained width, unlimited height
        int maxW = 0,
            totalH = 0;
        foreach (var child in Children)
        {
            if (!child.Visible)
                continue;
            var childSize = child.MeasureOverride(new Size(Math.Max(widthBudget - ep.Horizontal, 0), int.MaxValue));
            var m = child.Margin;
            maxW = Math.Max(maxW, childSize.Width + m.Horizontal);
            totalH += childSize.Height + m.Vertical;
        }

        return new Size(HasExplicitWidth ? Width : maxW + ep.Horizontal, HasExplicitHeight ? Height : totalH + ep.Vertical);
    }

    public override void PerformLayout()
    {
        var ep = GetEffectivePadding();
        Rectangle bounds;

        if (IsVisualNode)
        {
            if (Width <= 0 || Height <= 0)
                return;
            bounds = new Rectangle(0, 0, Width, Height);
        }
        else
        {
            if (Handle == IntPtr.Zero)
                return;
            NativeMethods.GetClientRect(Handle, out var rect);
            bounds = new Rectangle(0, 0, rect.Width, rect.Height);
        }

        if (Layout is not null)
        {
            Layout.Arrange(Children, bounds, ep);
        }
        else
        {
            // Auto-fill: children fill the panel's inner bounds (an explicitly-sized
            // child keeps its size and pins to the top-left instead of stretching).
            var inner = new Rectangle(ep.Left, ep.Top, bounds.Width - ep.Horizontal, bounds.Height - ep.Vertical);
            foreach (var child in Children)
                ArrangeFill(child, inner);
        }
    }

    protected internal override void OnResize()
    {
        PerformLayout();
    }
}
