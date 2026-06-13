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
        // Defaults come from current tokens; ComputeBoxStyle re-reads them on
        // every theme/radius axis change so live switching reshapes the card
        // without callers refreshing properties manually.
        CornerRadius = Tokens.RadiusLg;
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
        // page — a softer lift than a floating overlay (its own CardElevation
        // token, not the overlay Medium ramp). The shadow is preset-aware (a
        // neutral shadow under Default, a primary glow under Sci-fi).
        var baseStyle = base.ComputeBoxStyle();
        return baseStyle with { Radius = new CornerRadius(Tokens.RadiusLg), Shadows = Tokens.CardElevationMedium };
    }

    protected internal override void OnThemeChanged()
    {
        // CornerRadius tracks the Radius axis, so re-pull it on theme change.
        CornerRadius = Tokens.RadiusLg;
        // The variant border colour comes from theme tokens, so re-resolve it too.
        ApplyBorderVariant();
        base.OnThemeChanged();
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
            bounds = new Rectangle(0, 0, rect.Width, rect.Height);
        }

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
