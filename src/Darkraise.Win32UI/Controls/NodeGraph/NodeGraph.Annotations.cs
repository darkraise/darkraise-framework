namespace Darkraise.Win32UI.Controls;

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
}
