namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A single-child container that draws a border around its content — the framework's explicit border
/// primitive (WPF-style <c>Border</c>). Colour, per-edge thickness, and corner radius are the universal
/// <see cref="Control.BorderColor"/> / <see cref="Control.BorderThickness"/> / <see cref="Control.CornerRadius"/>
/// knobs; left unset they default to a 1px theme border with the theme corner radius. The border, padding,
/// and optional <see cref="Background"/> all route through the shared box model.
/// </summary>
public class Border : ContainerControl
{
    private Color? _background;
    private Control? _child;

    public Border()
    {
        UsesBoxModel = true;
    }

    /// <summary>Optional solid fill painted behind the child (inside the border). Default: none (transparent).</summary>
    public Color? Background
    {
        get => _background;
        set
        {
            if (_background == value)
                return;
            _background = value;
            InvalidateBoxStyle();
        }
    }

    /// <summary>The single hosted child. Setting it replaces (and disposes) the previous child.</summary>
    public Control? Child
    {
        get => _child;
        set
        {
            if (ReferenceEquals(_child, value))
                return;
            if (_child is { } old)
            {
                _child = null;
                Remove(old);
            }
            _child = value;
            if (value is not null)
                Add(value);
            RequestHostLayout();
        }
    }

    // The effective per-edge thickness used for layout: the BorderThickness override, else the 1px default.
    private BorderThickness EffectiveThickness => BorderThickness ?? new BorderThickness(1);

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = _background,
            // Defaults; the universal Control knobs override colour/thickness/radius (applied centrally).
            BorderColor = Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusLg),
            // A border box clips its content to the (rounded) inner edge — content stays inside the frame.
            ClipChildren = true,
        };

    protected internal override void OnThemeChanged()
    {
        // The default border colour and radius come from theme tokens, so re-resolve.
        InvalidateBoxStyle();
        base.OnThemeChanged();
    }

    public override Size MeasureOverride(Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(AuthoredWidth, AuthoredHeight);

        var t = EffectiveThickness;
        int chromeW = (int)MathF.Ceiling(t.Left) + (int)MathF.Ceiling(t.Right) + Padding.Horizontal;
        int chromeH = (int)MathF.Ceiling(t.Top) + (int)MathF.Ceiling(t.Bottom) + Padding.Vertical;

        int childW = 0,
            childH = 0;
        if (_child is { Visible: true })
        {
            int aw = (HasExplicitWidth ? AuthoredWidth : available.Width) - chromeW;
            int ah = (HasExplicitHeight ? AuthoredHeight : available.Height) - chromeH;
            var cs = _child.Measure(new Size(Math.Max(0, aw), Math.Max(0, ah)));
            childW = cs.Width + _child.Margin.Horizontal;
            childH = cs.Height + _child.Margin.Vertical;
        }

        return new Size(
            HasExplicitWidth ? AuthoredWidth : childW + chromeW,
            HasExplicitHeight ? AuthoredHeight : childH + chromeH
        );
    }

    public override void PerformLayout()
    {
        if (_child is null)
            return;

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

        var t = EffectiveThickness;
        int l = (int)MathF.Ceiling(t.Left) + Padding.Left;
        int top = (int)MathF.Ceiling(t.Top) + Padding.Top;
        int r = (int)MathF.Ceiling(t.Right) + Padding.Right;
        int b = (int)MathF.Ceiling(t.Bottom) + Padding.Bottom;
        var inner = new Rectangle(l, top, Math.Max(0, bounds.Width - l - r), Math.Max(0, bounds.Height - top - b));
        ArrangeFill(_child, inner);
    }

    protected internal override void OnResize() => PerformLayout();
}
