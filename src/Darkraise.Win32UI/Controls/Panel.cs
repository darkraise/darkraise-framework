namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Surface level for dynamic theme-aware backgrounds.
/// </summary>
public enum SurfaceLevel { None, Background, Surface1, Surface2, Surface3 }

public class Panel : ContainerControl
{
    public Panel() { UsesBoxModel = true; }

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
        if (BackgroundColor.HasValue) return BackgroundColor.Value;

        return Surface switch
        {
            SurfaceLevel.Background => Tokens.Background,
            SurfaceLevel.Surface1 => Tokens.Surface1,
            SurfaceLevel.Surface2 => Tokens.Surface2,
            SurfaceLevel.Surface3 => Tokens.Surface3,
            _ => GetInheritedBackground(),
        };
    }

    private Color? GetEffectiveBorder() =>
        BorderColor ?? (ShowBorder ? Tokens.Border : null);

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
            ClipChildren = true,
        };
    }

    protected internal override void OnThemeChanged()
    {
        InvalidateBoxStyle();
    }

    public override Size MeasureOverride(Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(Width, Height);

        var ep = GetEffectivePadding();

        // Clamp available to non-negative
        var clampedAvailable = new Size(Math.Max(available.Width, 0), Math.Max(available.Height, 0));

        if (Layout is not null)
        {
            var measured = Layout.Measure(Children, clampedAvailable, ep);
            return new Size(
                HasExplicitWidth ? Width : measured.Width,
                HasExplicitHeight ? Height : measured.Height);
        }

        // No layout — measure children with constrained width, unlimited height
        int maxW = 0, totalH = 0;
        foreach (var child in Children)
        {
            if (!child.Visible) continue;
            var childSize = child.MeasureOverride(new Size(
                Math.Max(clampedAvailable.Width - ep.Horizontal, 0), int.MaxValue));
            var m = child.Margin;
            maxW = Math.Max(maxW, childSize.Width + m.Horizontal);
            totalH += childSize.Height + m.Vertical;
        }

        return new Size(
            HasExplicitWidth ? Width : maxW + ep.Horizontal,
            HasExplicitHeight ? Height : totalH + ep.Vertical);
    }

    public override void PerformLayout()
    {
        var ep = GetEffectivePadding();
        Rectangle bounds;

        if (IsVisualNode)
        {
            if (Width <= 0 || Height <= 0) return;
            bounds = new Rectangle(0, 0, Width, Height);
        }
        else
        {
            if (Handle == IntPtr.Zero) return;
            NativeMethods.GetClientRect(Handle, out var rect);
            bounds = new Rectangle(0, 0, rect.Width, rect.Height);
        }

        if (Layout is not null)
        {
            Layout.Arrange(Children, bounds, ep);
        }
        else
        {
            // Auto-fill: children fill the panel's inner bounds
            var inner = new Rectangle(
                ep.Left, ep.Top,
                bounds.Width - ep.Horizontal,
                bounds.Height - ep.Vertical);
            foreach (var child in Children)
                child.ArrangeOverride(inner);
        }
    }

    protected internal override void OnResize()
    {
        PerformLayout();
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        // HWND mode: renderer doesn't run, so paint box chrome manually
        var style = CurrentBoxStyle;
        var w = (float)e.ClipBounds.Width;
        var h = (float)e.ClipBounds.Height;

        if (style.Background.HasValue && style.BorderColor.HasValue)
            e.Context.FillRoundedRectWithBorder(0, 0, w, h, style.Radius.Uniform,
                style.Background.Value, style.BorderColor.Value, style.BorderWidth);
        else if (style.Background.HasValue)
        {
            if (style.Radius.HasRounding)
                e.Context.FillRoundedRect(0, 0, w, h, style.Radius.Uniform, style.Background.Value);
            else
                e.Context.FillRectangle(0, 0, w, h, style.Background.Value);
        }
        else if (style.BorderColor.HasValue)
        {
            if (style.Radius.HasRounding)
                e.Context.DrawRoundedRect(0, 0, w, h, style.Radius.Uniform, style.BorderColor.Value);
            else
                e.Context.DrawRectangle(0, 0, w, h, style.BorderColor.Value);
        }
    }
}
