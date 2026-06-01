namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public class ToolBarBuilder : ViewBuilder<ToolBar, ToolBarBuilder>
{
    public ToolBarBuilder(params Control[] items)
        : base(new ToolBar())
    {
        foreach (var item in items)
            Control.Add(item);
    }
}
