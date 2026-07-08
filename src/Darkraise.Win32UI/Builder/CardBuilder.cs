namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>Fluent builder for <see cref="Card"/>.</summary>
public class CardBuilder : ViewBuilder<Card, CardBuilder>
{
    public CardBuilder(params Control[] children)
        : base(new Card())
    {
        foreach (var child in children)
            Control.Add(child);
    }

    /// <summary>Sets the theme-aware surface role (defaults to Raised).</summary>
    public CardBuilder Surface(SurfaceLevel level)
    {
        Control.Surface = level;
        return this;
    }

    /// <summary>Sets the corner radius in pixels.</summary>
    public CardBuilder CornerRadius(int r)
    {
        Control.CornerRadius = r;
        return this;
    }

    /// <summary>Hides the card border.</summary>
    public CardBuilder NoBorder()
    {
        Control.ShowBorder = false;
        return this;
    }

    /// <summary>Sets the layout manager arranging the children.</summary>
    public CardBuilder Layout(ILayoutManager layout)
    {
        Control.Layout = layout;
        return this;
    }

    /// <summary>Set the border colour variant (Default / Accent / Success / Info / Warning / Destructive).</summary>
    public CardBuilder BorderVariant(SemanticVariant variant)
    {
        Control.BorderVariant = variant;
        return this;
    }

    /// <summary>Set a custom border colour (selects <see cref="SemanticVariant.Custom"/>).</summary>
    public CardBuilder CustomBorder(Color color)
    {
        Control.CustomBorderColor = color;
        Control.BorderVariant = SemanticVariant.Custom;
        return this;
    }
}
