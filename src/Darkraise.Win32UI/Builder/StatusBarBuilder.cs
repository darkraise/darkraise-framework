namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public class StatusBarBuilder : ViewBuilder<StatusBar, StatusBarBuilder>
{
    public StatusBarBuilder(params Control[] items)
        : base(new StatusBar())
    {
        foreach (var item in items)
            Control.Add(item);
    }
}
