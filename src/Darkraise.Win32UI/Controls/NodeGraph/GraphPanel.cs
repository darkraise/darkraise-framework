namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A container pinned to a canvas corner, hosting caller-supplied content. Lives in the overlay
/// layer, so it neither pans nor scales.
/// </summary>
public sealed class GraphPanel : ContainerControl
{
    public GraphPanel(GraphPanelPosition position, Control content)
    {
        ArgumentNullException.ThrowIfNull(content);
        Position = position;
        IsVisualNode = true;
        UsesBoxModel = true;
        Content = content;
        Add(content);
    }

    public GraphPanelPosition Position { get; set; }

    /// <summary>Distance from the canvas edge, in logical units. Null tracks the theme.</summary>
    public int? Inset { get; set; }

    /// <summary>Null <see cref="Inset"/> tracks the theme's medium spacing step so panels follow density changes.</summary>
    internal int EffectiveInset => Inset ?? Tokens.SpacingMd;

    public Control Content { get; }

    public override void PerformLayout()
    {
        var measured = Content.Measure(new Size(int.MaxValue, int.MaxValue));
        SetAuthoredWidth(measured.Width);
        SetAuthoredHeight(measured.Height);
        Content.ArrangeOverride(new Rectangle(0, 0, Width, Height));
    }

    protected override BoxStyle ComputeBoxStyle() => new();
}
