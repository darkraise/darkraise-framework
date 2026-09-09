namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Panel content that sizes itself to the room the canvas has. A <see cref="GraphPanel"/> measures
/// its content against an unbounded space, so content taller or wider than the canvas would hang
/// off the edge; this is how the graph tells it what it may actually use, inset included.
/// </summary>
public interface IGraphPanelContent
{
    void SetAvailableSize(int width, int height);
}
