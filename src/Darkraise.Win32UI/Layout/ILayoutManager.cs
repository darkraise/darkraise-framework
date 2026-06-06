namespace Darkraise.Win32UI.Layout;

public interface ILayoutManager
{
    Size Measure(IReadOnlyList<Controls.Control> children, Size available, Padding padding);
    void Arrange(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding);

    /// <summary>
    /// Called when a child is removed from the container so the layout can drop any
    /// per-child state it tracks (preventing it from pinning the removed control).
    /// </summary>
    void OnChildRemoved(Controls.Control child) { }
}
