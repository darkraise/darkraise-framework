namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Implemented by a graph node's content when it can draw itself at two levels of detail. The
/// graph tells it which to use as the node's drawn size crosses <see cref="GraphViewportOptions.DetailFloor"/>.
/// <para>
/// The framework cannot make this choice on the content's behalf. A card paints its own fill,
/// outline, label and icon, and only the card knows which of those is the silhouette that still
/// reads at a quarter zoom and which is the detail that turns into noise — skipping the content
/// wholesale erases the node instead of simplifying it.
/// </para>
/// </summary>
public interface IGraphNodeDetail
{
    /// <summary>
    /// Called when the node crosses the graph's detail floor, and once when the content is first
    /// measured. False means the node is drawn too small for its detail to be legible.
    /// </summary>
    void SetDetailVisible(bool visible);
}
