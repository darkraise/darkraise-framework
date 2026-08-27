namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A themed card container — Panel with the Raised surface role, border, rounded corners, and a subtle drop shadow.
/// Common pattern for grouping related content with visual separation.
/// </summary>
public class Card : Panel
{
    public Card()
    {
        Surface = SurfaceLevel.Raised;
        ShowBorder = true;
        // ComputeBoxStyle reads Tokens.RadiusLg live, so the corner radius tracks the Radius axis on
        // every theme change without callers refreshing properties manually.
        Padding = new Padding(Tokens.ContainerPadding);
        Layout = new StackLayout(Orientation.Vertical, Tokens.StackGap);
    }

    private SemanticVariant _borderVariant = SemanticVariant.Default;
    private Color _customBorderColor; // alpha 0 = unset → falls back to the active accent

    /// <summary>
    /// Border colour variant. <see cref="SemanticVariant.Default"/> is the neutral theme border;
    /// the semantic variants recolour the border to their token set; <see cref="SemanticVariant.Custom"/>
    /// uses <see cref="CustomBorderColor"/>.
    /// </summary>
    public SemanticVariant BorderVariant
    {
        get => _borderVariant;
        set
        {
            _borderVariant = value;
            ApplyBorderVariant();
        }
    }

    /// <summary>
    /// Border colour used when <see cref="BorderVariant"/> is <see cref="SemanticVariant.Custom"/>.
    /// Any colour is accepted — one of the 18 theme accent swatches via
    /// <see cref="Theming.AccentColor.GetBaseColor"/>, or an arbitrary <see cref="Color"/>.
    /// </summary>
    public Color CustomBorderColor
    {
        get => _customBorderColor;
        set
        {
            _customBorderColor = value;
            if (_borderVariant == SemanticVariant.Custom)
                ApplyBorderVariant();
        }
    }

    private void ApplyBorderVariant()
    {
        // Drives Panel.BorderColor, which overrides the default border. Null (Default) keeps the
        // existing neutral border that Card always shows.
        BorderColor = _borderVariant.ResolveBorder(Tokens, _customBorderColor);
        InvalidateBoxStyle();
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        // Cards carry a fixed, gentle drop shadow so they read as lifted off the
        // page — the §5 Raise1 level (a softer lift than the Raise2 popover/menu
        // ramp).
        var baseStyle = base.ComputeBoxStyle();
        return baseStyle with { Radius = new CornerRadius(Tokens.RadiusLg), Shadows = Tokens.Raise1 };
    }

    protected internal override void OnThemeChanged()
    {
        // The variant border colour comes from theme tokens, so re-resolve it; the corner radius is read
        // live in ComputeBoxStyle, so base.OnThemeChanged's InvalidateBoxStyle picks up the new axis.
        ApplyBorderVariant();
        // The constructor snapshots StackGap into the StackLayout at construction time, so a live
        // density switch must re-snapshot it too, or the child gap goes stale (Collapsible/AdornedInput idiom).
        Layout = new StackLayout(Orientation.Vertical, Tokens.StackGap);
        // base.OnThemeChanged() MUST run before RequestHostLayout(): it stamps Control's theme-generation
        // counter, which is what stops a re-entrant layout pass (e.g. a Transition re-touching OwnerWindow
        // in EnsureChildTree) from seeing this control as still theme-stale and calling back into
        // OnThemeChanged() again. Requesting layout first left the stamp uncommitted during that
        // re-entrant pass, recursing indefinitely (stack overflow) whenever a Card lived inside a
        // Transition during a live theme change. Every other OnThemeChanged override in the framework
        // follows base-first (see Stack/Grid/AdornedInput/Collapsible) — keep this one consistent.
        base.OnThemeChanged();
        RequestHostLayout();
    }

    /// <summary>
    /// Override layout: when Card has explicit height and a single child,
    /// fill the child to available space (so ScrollViewer fills the Card).
    /// When multiple children, use StackLayout normally.
    /// </summary>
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

        // Card re-implements PerformLayout and never calls base, so it resolves for itself — against
        // its own padding-inset content box, which is narrower than the width an ancestor would use.
        ResolveResponsive(bounds.Width - ep.Horizontal, widthIsImposed: MeasuredWidthWasImposed);

        var inner = new Rectangle(ep.Left, ep.Top, bounds.Width - ep.Horizontal, bounds.Height - ep.Vertical);

        // Single child + fixed height → fill child to inner bounds
        // This lets ScrollViewer fill the Card and scroll internally
        if (HasExplicitHeight && Children.Count == 1)
        {
            ArrangeFill(Children[0], inner);
            return;
        }

        // Multiple children → use StackLayout for content-sized layout
        if (Layout is not null)
            Layout.Arrange(Children, bounds, ep);
        else
            foreach (var child in Children)
                ArrangeFill(child, inner);
    }
}
