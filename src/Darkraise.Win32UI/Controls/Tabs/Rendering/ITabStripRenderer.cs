namespace Darkraise.Win32UI.Controls.Tabs.Rendering;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public interface ITabStripRenderer
{
    bool SupportsPosition(TabPosition position);
    TabHeaderPadding GetHeaderPadding(TabPosition position);
    Size MeasureHeader(TabItem item, IDrawingContext ctx, in TabMeasureContext mc);
    void PaintStrip(IDrawingContext ctx, in TabStripRenderContext rc);
}
