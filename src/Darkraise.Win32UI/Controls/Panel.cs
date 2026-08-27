namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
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
    public Color? BackgroundColor
    {
        get => _backgroundColor;
        set
        {
            if (_backgroundColor == value)
                return;
            _backgroundColor = value;
            InvalidateHostSurfaces();
            InvalidateBoxStyle();
        }
    }

    private Color? _backgroundColor;

    /// <summary>
    /// Dynamic theme-aware background. Reads from ThemeTokens on each paint.
    /// Set to Surface1 for card-like panels. Default: None (transparent/inherited).
    /// </summary>
    public SurfaceLevel Surface
    {
        get => _surface;
        set
        {
            if (_surface == value)
                return;
            _surface = value;
            InvalidateHostSurfaces();
            InvalidateBoxStyle();
        }
    }

    private SurfaceLevel _surface = SurfaceLevel.None;

    /// <summary>
    /// A surface panel is what its children rest on (<see cref="Control.HostSurface"/>). A custom
    /// <see cref="BackgroundColor"/> is outside the token ladder and provides nothing — consumers
    /// that need laddered state steps on such a panel declare <see cref="Control.HostSurfaceOverride"/>.
    /// </summary>
    protected internal override SurfaceLevel? ProvidedSurface =>
        BackgroundColor.HasValue
            ? null
            : _surface switch
            {
                SurfaceLevel.None => null,
                SurfaceLevel.Background => SurfaceLevel.Base,
                _ => _surface,
            };

    /// <summary>
    /// When true, draws a 1px theme-aware border (<c>Tokens.Border</c>). Colour, per-edge thickness, and
    /// corner radius can be further set through the universal <see cref="Control.BorderColor"/>,
    /// <see cref="Control.BorderThickness"/>, and <see cref="Control.CornerRadius"/> knobs on the base.
    /// </summary>
    public bool ShowBorder
    {
        get => _showBorder;
        set
        {
            if (_showBorder == value)
                return;
            _showBorder = value;
            InvalidateBoxStyle();
        }
    }

    private bool _showBorder;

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

    // Per-edge border inset applied to measure/layout — only when an explicit per-edge BorderThickness
    // override is set (which always renders a border). The historical uniform/ShowBorder case keeps the
    // padding-only layout so existing bordered panels (e.g. Card) don't shift by a pixel.
    private (int Left, int Top, int Right, int Bottom) BorderLayoutInset() =>
        BorderThickness is { } bt
            ? (
                (int)MathF.Ceiling(bt.Left),
                (int)MathF.Ceiling(bt.Top),
                (int)MathF.Ceiling(bt.Right),
                (int)MathF.Ceiling(bt.Bottom)
            )
            : (0, 0, 0, 0);

    protected Padding GetEffectivePadding() => Padding;

    protected override BoxStyle ComputeBoxStyle()
    {
        var hasBg = BackgroundColor.HasValue || Surface != SurfaceLevel.None;
        var bg = hasBg ? GetPaintedBackground() : (Color?)null;
        var border = ShowBorder ? Tokens.Border : (Color?)null;
        return new BoxStyle
        {
            Background = bg,
            BorderColor = border,
            BorderWidth = border.HasValue ? 1f : 0f,
            // Radius / per-edge BorderThickness / explicit BorderColor are applied centrally by Control
            // from the universal override knobs; a plain panel stays square unless CornerRadius is set.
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

    /// <summary>
    /// Whether the most recent measure offered a bounded width — i.e. whether this panel's width is
    /// imposed from outside rather than hugged from its own content. Carried from measure to arrange
    /// because <see cref="PerformLayout"/> sees only the final bounds and cannot tell the difference:
    /// a hug panel is arranged at exactly the width its own children produced, and resolving against
    /// that width is what makes rules oscillate. Defaults true so a directly-arranged root panel
    /// (a Window's content, and most tests) still resolves.
    /// </summary>
    private protected bool MeasuredWidthWasImposed { get; private set; } = true;

    private protected override object? ReadResponsiveValueCore(ResponsiveProperty property) =>
        property == ResponsiveProperty.LayoutManager ? Layout : base.ReadResponsiveValueCore(property);

    private protected override void WriteResponsiveValueCore(ResponsiveProperty property, object? value)
    {
        if (property == ResponsiveProperty.LayoutManager)
            Layout = (ILayoutManager?)value;
        else
            base.WriteResponsiveValueCore(property, value);
    }

    public override Size MeasureOverride(Size available)
    {
        MeasuredWidthWasImposed = HasExplicitWidth || available.Width < int.MaxValue / 2;

        // Resolve before measuring: a rule that hides a child must take effect before the layout
        // manager skips it. ResolveResponsive refuses an unbounded (hug) offer itself.
        ResolveResponsive(
            (HasExplicitWidth ? Width : available.Width) - GetEffectivePadding().Horizontal,
            widthIsImposed: MeasuredWidthWasImposed
        );

        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(AuthoredWidth, AuthoredHeight);

        var ep = GetEffectivePadding();
        var (il, it, ir, ib) = BorderLayoutInset();
        int borderH = il + ir,
            borderV = it + ib;

        // When a dimension is fixed, measure children against THAT size, not the
        // larger size the parent offered — otherwise a wrapping child measures its
        // height at the wrong width and the panel reports a too-short height.
        int widthBudget = HasExplicitWidth ? AuthoredWidth : Math.Max(available.Width, 0);
        int heightBudget = HasExplicitHeight ? AuthoredHeight : Math.Max(available.Height, 0);

        if (Layout is not null)
        {
            var inner = new Size(Math.Max(0, widthBudget - borderH), Math.Max(0, heightBudget - borderV));
            var measured = Layout.Measure(Children, inner, ep);
            return new Size(
                HasExplicitWidth ? AuthoredWidth : measured.Width + borderH,
                HasExplicitHeight ? AuthoredHeight : measured.Height + borderV
            );
        }

        // No layout — measure children with constrained width, unlimited height
        int maxW = 0,
            totalH = 0;
        foreach (var child in Children)
        {
            if (!child.Visible)
                continue;
            var childSize = child.Measure(new Size(Math.Max(widthBudget - ep.Horizontal - borderH, 0), int.MaxValue));
            var m = child.Margin;
            maxW = Math.Max(maxW, childSize.Width + m.Horizontal);
            totalH += childSize.Height + m.Vertical;
        }

        return new Size(
            HasExplicitWidth ? AuthoredWidth : maxW + ep.Horizontal + borderH,
            HasExplicitHeight ? AuthoredHeight : totalH + ep.Vertical + borderV
        );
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
            // GetClientRect reports physical pixels; the arrange pass below runs in logical units.
            float scale = DpiUtil.ScaleFor(Handle);
            bounds = new Rectangle(0, 0, DpiUtil.ToLogical(rect.Width, scale), DpiUtil.ToLogical(rect.Height, scale));
        }

        // Inset the layout bounds by the per-edge border so children sit inside it, not over it (no-op
        // for the historical uniform/no-BorderThickness case — see BorderLayoutInset).
        var (il, it, ir, ib) = BorderLayoutInset();
        if (il != 0 || it != 0 || ir != 0 || ib != 0)
            bounds = new Rectangle(
                bounds.X + il,
                bounds.Y + it,
                Math.Max(0, bounds.Width - il - ir),
                Math.Max(0, bounds.Height - it - ib)
            );

        // The arranged width is authoritative — but only when it was imposed from outside. A hug
        // panel is arranged at the width its own children produced, so querying it would oscillate.
        ResolveResponsive(bounds.Width - ep.Horizontal, widthIsImposed: MeasuredWidthWasImposed);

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
