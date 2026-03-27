namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public class TabControlBuilder : ViewBuilder<TabControl, TabControlBuilder>
{
    public TabControlBuilder(params TabItem[] tabs) : base(new TabControl())
    {
        foreach (var tab in tabs) Control.Tabs.Add(tab);
    }

    public TabControlBuilder Tab(string header, Control content)
    {
        Control.Tabs.Add(new TabItem(header, content));
        return this;
    }

    public TabControlBuilder Tab(string header, Func<Control> factory)
    {
        Control.Tabs.Add(new TabItem(header, factory));
        return this;
    }

    public TabControlBuilder ActiveTab(int index)
    {
        Control.ActiveTabIndex = index;
        return this;
    }

    public TabControlBuilder Position(TabPosition position)
    {
        Control.TabPosition = position;
        return this;
    }

    public TabControlBuilder OnActiveTabChanged(Action<int> handler)
    {
        Control.ActiveTabChanged += handler;
        return this;
    }
}
