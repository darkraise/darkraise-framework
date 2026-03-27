namespace Darkraise.Win32UI.Layout;

public interface ILayoutManager
{
    Size Measure(IReadOnlyList<Controls.Control> children, Size available, Padding padding);
    void Arrange(IReadOnlyList<Controls.Control> children, Rectangle bounds, Padding padding);
}
