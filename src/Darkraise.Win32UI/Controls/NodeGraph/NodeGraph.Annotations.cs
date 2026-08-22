namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    /// <summary>
    /// An annotation changed something the canvas paints. Annotations carry no routed geometry, so
    /// unlike a node move this evicts no cache — a repaint is the whole of the response.
    /// </summary>
    internal void OnAnnotationChanged(GraphAnnotation annotation) => Invalidate();

    private GraphAnnotationCollection? _annotations;

    /// <summary>
    /// The annotation layer, painted behind the edges. Created on first use, so a graph that never
    /// annotates allocates nothing and the constructor stays untouched. (<see cref="Overlay"/> uses
    /// the same lazy idiom but not the same effect — the constructor forces it.)
    /// </summary>
    public GraphAnnotationCollection Annotations => _annotations ??= new GraphAnnotationCollection(this);

    /// <summary>Raised after an annotation joins the graph. See <see cref="NodeAdded"/>.</summary>
    public event EventHandler<GraphAnnotationEventArgs>? AnnotationAdded;

    /// <summary>Raised after an annotation leaves the graph.</summary>
    public event EventHandler<GraphAnnotationEventArgs>? AnnotationRemoved;

    internal void OnAnnotationAdded(GraphAnnotation annotation)
    {
        Invalidate();
        AnnotationAdded?.Invoke(this, new GraphAnnotationEventArgs(annotation));
    }

    internal void OnAnnotationRemoved(GraphAnnotation annotation)
    {
        Invalidate();
        AnnotationRemoved?.Invoke(this, new GraphAnnotationEventArgs(annotation));
    }

    [ThemeExempt("annotation geometry - the inset of the caption from the rectangle, in graph units")]
    private const float AnnotationTextInset = 6f;

    [ThemeExempt("annotation geometry - border weight while selected, deliberately heavier than at rest")]
    private const float AnnotationSelectedBorderWidth = 2f;

    [ThemeExempt("annotation geometry - border weight at rest")]
    private const float AnnotationBorderWidth = 1f;

    internal int AnnotationPaintCountForTests { get; private set; }

    /// <summary>
    /// Paint the annotation layer. Called from <see cref="OnPaintContent"/> between the background
    /// and the edges, inside the viewport transform that method has already established — so these
    /// coordinates are graph units, exactly like a node's.
    /// </summary>
    private void PaintAnnotations(IDrawingContext ctx)
    {
        if (_annotations is null)
            return;

        foreach (var annotation in _annotations)
        {
            if (!annotation.Visible)
                continue;

            ctx.FillRoundedRectWithBorder(
                annotation.X,
                annotation.Y,
                annotation.Width,
                annotation.Height,
                Tokens.RadiusMd,
                annotation.Fill ?? Tokens.SurfaceRaised,
                // Tokens.Primary is a ColorSet, not a Color — .Base is the swatch, exactly as the
                // edge painter and the minimap already do it.
                annotation.Selected
                    ? Tokens.Primary.Base
                    : annotation.Stroke ?? Tokens.Border,
                annotation.Selected ? AnnotationSelectedBorderWidth : AnnotationBorderWidth
            );

            if (!string.IsNullOrEmpty(annotation.Text))
                ctx.DrawText(
                    annotation.Text,
                    Tokens.FontFamily,
                    Tokens.FontSizeCaption,
                    0,
                    Tokens.ForegroundMuted,
                    annotation.X + AnnotationTextInset,
                    annotation.Y + AnnotationTextInset,
                    MathF.Max(0f, annotation.Width - AnnotationTextInset * 2f),
                    MathF.Max(0f, annotation.Height - AnnotationTextInset * 2f),
                    wordWrap: true
                );

            AnnotationPaintCountForTests++;
        }
    }
}
