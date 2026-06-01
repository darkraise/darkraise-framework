namespace Darkraise.Win32UI.Controls.LayoutPrimitives;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;

/// <summary>How a <see cref="Viewbox"/> scales its child to fill the available space.</summary>
public enum ViewboxStretch
{
    /// <summary>No scaling; the child keeps its natural size (overflow is clipped).</summary>
    None,

    /// <summary>Scale each axis independently to fill — distorts aspect ratio.</summary>
    Fill,

    /// <summary>Scale uniformly to fit entirely within the box (letterboxed).</summary>
    Uniform,

    /// <summary>Scale uniformly to cover the box entirely (overflow is clipped).</summary>
    UniformToFill,
}

/// <summary>Limits the directions in which a <see cref="Viewbox"/> may scale its child.</summary>
public enum ViewboxStretchDirection
{
    Both,
    UpOnly,
    DownOnly,
}

/// <summary>
/// WPF-style <c>Viewbox</c>: scales a single child to fit the box per
/// <see cref="Stretch"/>. The child is measured and arranged at its natural size;
/// the scale is applied at paint time and inverted during hit-testing, so input
/// inside a scaled Viewbox still lands correctly.
/// </summary>
public class Viewbox : Panel
{
    private float _scaleX = 1f;
    private float _scaleY = 1f;
    private float _offsetX;
    private float _offsetY;

    public ViewboxStretch Stretch { get; set; } = ViewboxStretch.Uniform;
    public ViewboxStretchDirection StretchDirection { get; set; } = ViewboxStretchDirection.Both;

    // UniformToFill / None may render content larger than the box; clip to bounds.
    protected override bool ClipsContent => true;

    private Control? Child => Children.Count > 0 ? Children[0] : null;

    public override Size MeasureOverride(Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(Width, Height);

        var child = Child;
        if (child is null)
            return new Size(HasExplicitWidth ? Width : 0, HasExplicitHeight ? Height : 0);

        var natural = child.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        var ep = Padding;

        int w = HasExplicitWidth
            ? Width
            : (
                Stretch == ViewboxStretch.None || available.Width >= int.MaxValue
                    ? natural.Width + ep.Horizontal
                    : available.Width
            );
        int h = HasExplicitHeight
            ? Height
            : (
                Stretch == ViewboxStretch.None || available.Height >= int.MaxValue
                    ? natural.Height + ep.Vertical
                    : available.Height
            );

        return new Size(w, h);
    }

    public override void PerformLayout()
    {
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

        var child = Child;
        if (child is null)
            return;

        var natural = child.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        int nw = Math.Max(natural.Width, 1);
        int nh = Math.Max(natural.Height, 1);

        var ep = Padding;
        int availW = Math.Max(bounds.Width - ep.Horizontal, 0);
        int availH = Math.Max(bounds.Height - ep.Vertical, 0);

        float fitX = availW / (float)nw;
        float fitY = availH / (float)nh;

        (float sx, float sy) = Stretch switch
        {
            ViewboxStretch.Fill => (fitX, fitY),
            ViewboxStretch.Uniform => (Math.Min(fitX, fitY), Math.Min(fitX, fitY)),
            ViewboxStretch.UniformToFill => (Math.Max(fitX, fitY), Math.Max(fitX, fitY)),
            _ => (1f, 1f),
        };

        if (StretchDirection == ViewboxStretchDirection.UpOnly)
        {
            sx = Math.Max(sx, 1f);
            sy = Math.Max(sy, 1f);
        }
        else if (StretchDirection == ViewboxStretchDirection.DownOnly)
        {
            sx = Math.Min(sx, 1f);
            sy = Math.Min(sy, 1f);
        }

        _scaleX = sx;
        _scaleY = sy;
        _offsetX = ep.Left + (availW - nw * sx) / 2f;
        _offsetY = ep.Top + (availH - nh * sy) / 2f;

        // Child lives at natural size; the renderer applies scale + offset.
        child.ArrangeOverride(new Rectangle(0, 0, nw, nh));
    }

    internal override ChildRenderTransform? GetChildRenderTransform() =>
        new ChildRenderTransform(_scaleX, _scaleY, _offsetX, _offsetY);
}
