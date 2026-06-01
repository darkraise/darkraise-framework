namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Single-child container that enforces an aspect ratio on its sole
/// child during arrange. Mirrors the web template's <c>&lt;AspectRatio&gt;</c>.
/// </summary>
public class AspectRatio : ContainerControl
{
    public AspectRatio()
    {
        UsesBoxModel = true;
    }

    /// <summary>Width divided by height (e.g. 16/9, 4/3, 1).</summary>
    public float Ratio { get; set; } = 16f / 9f;

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Layout.Size(Width, Height);
        if (HasExplicitWidth)
            return new Layout.Size(Width, (int)(Width / Ratio));
        if (HasExplicitHeight)
            return new Layout.Size((int)(Height * Ratio), Height);
        int w = available.Width;
        return new Layout.Size(w, (int)(w / Ratio));
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        foreach (var child in Children)
        {
            child.IsVisualNode = true;
            child.ArrangeOverride(new Rectangle(0, 0, bounds.Width, bounds.Height));
        }
    }
}
