namespace Darkraise.Win32UI.Controls.LayoutPrimitives;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Max-width centered container. Mirrors the web template's
/// <c>&lt;Container&gt;</c> primitive with a fixed pixel-width ladder that
/// matches Tailwind's <c>max-w-*</c> breakpoints at 96 DPI:
/// <list type="bullet">
///   <item><see cref="ContainerSize.Sm"/> — 640px (Tailwind <c>max-w-sm</c>)</item>
///   <item><see cref="ContainerSize.Md"/> — 768px (Tailwind <c>max-w-md</c>)</item>
///   <item><see cref="ContainerSize.Lg"/> — 1024px (Tailwind <c>max-w-lg</c>)</item>
///   <item><see cref="ContainerSize.Xl"/> — 1280px (Tailwind <c>max-w-xl</c>)</item>
///   <item><see cref="ContainerSize.XXl"/> — 1536px (Tailwind <c>max-w-2xl</c>)</item>
///   <item><see cref="ContainerSize.Prose"/> — 720px (Tailwind <c>max-w-prose</c>)</item>
///   <item><see cref="ContainerSize.Full"/> — uncapped</item>
/// </list>
/// Padding follows the discrete spacing scale, with a <see cref="ContainerPadding.Density"/>
/// option that defers to <c>Tokens.ContainerPadding</c>.
/// </summary>
public class Container : Panel
{
    public enum ContainerSize { Sm, Md, Lg, Xl, XXl, Prose, Full }
    public enum ContainerPadding { None, Sm, Md, Lg, Density }

    private ContainerSize _size = ContainerSize.Lg;
    private ContainerPadding _padding = ContainerPadding.Md;

    public Container()
    {
        // Center the content area horizontally with a stack layout — the
        // single child slot lives at the centered position once Arrange
        // resolves the max-width clamp.
        Layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.Center };
        Padding = new Padding(ResolvePadding(_padding));
    }

    public ContainerSize Size
    {
        get => _size;
        set { _size = value; if (IsVisualNode) PerformLayout(); }
    }

    public ContainerPadding PaddingScale
    {
        get => _padding;
        set
        {
            _padding = value;
            Padding = new Padding(ResolvePadding(value));
            InvalidateBoxStyle();
        }
    }

    public override Size MeasureOverride(Size available)
    {
        // Clamp the offered width to the requested size; height passes through.
        int cap = MaxWidthPx(_size);
        var clamped = new Size(
            cap == 0 ? available.Width : System.Math.Min(available.Width, cap),
            available.Height);
        return base.MeasureOverride(clamped);
    }

    public override void PerformLayout()
    {
        // The base Panel arranges children inside the full bounds; for
        // Container we want children to occupy at most MaxWidthPx, centered.
        // Re-route through StackLayout with Align=Center which already does
        // exactly that when the child is narrower than the bounds.
        base.PerformLayout();
    }

    private static int MaxWidthPx(ContainerSize size) => size switch
    {
        ContainerSize.Sm    => 640,
        ContainerSize.Md    => 768,
        ContainerSize.Lg    => 1024,
        ContainerSize.Xl    => 1280,
        ContainerSize.XXl   => 1536,
        ContainerSize.Prose => 720,
        ContainerSize.Full  => 0,
        _                   => 1024,
    };

    private int ResolvePadding(ContainerPadding p) => p switch
    {
        ContainerPadding.None    => 0,
        ContainerPadding.Sm      => 8,
        ContainerPadding.Md      => 16,
        ContainerPadding.Lg      => 24,
        ContainerPadding.Density => Tokens.ContainerPadding,
        _                        => 16,
    };

    protected internal override void OnThemeChanged()
    {
        if (_padding == ContainerPadding.Density)
            Padding = new Padding(ResolvePadding(_padding));
        base.OnThemeChanged();
    }
}
