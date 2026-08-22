namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    /// <summary>
    /// An annotation changed something the canvas paints. Annotations carry no routed geometry, so
    /// unlike a node move this evicts no cache — a repaint is the whole of the response.
    /// </summary>
    internal void OnAnnotationChanged(GraphAnnotation annotation) => Invalidate();
}
