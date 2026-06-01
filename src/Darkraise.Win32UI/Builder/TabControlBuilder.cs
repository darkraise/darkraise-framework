namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Animation;

public sealed class TabControlBuilder : ViewBuilder<TabControl, TabControlBuilder>
{
    public TabControlBuilder()
        : base(new TabControl()) { }

    public TabControlBuilder Position(TabPosition position)
    {
        Control.Position = position;
        return this;
    }

    public TabControlBuilder Variant(TabVariant variant)
    {
        Control.Variant = variant;
        return this;
    }

    public TabControlBuilder Sizing(TabSizing sizing, int min = 80, int max = 240, int fixedWidth = 160)
    {
        Control.Sizing = sizing;
        Control.MinTabWidth = min;
        Control.MaxTabWidth = max;
        Control.FixedTabWidth = fixedWidth;
        return this;
    }

    public TabControlBuilder OverflowMode(TabOverflowMode mode)
    {
        Control.OverflowMode = mode;
        return this;
    }

    public TabControlBuilder CanAddTabs(bool value)
    {
        Control.CanAddTabs = value;
        return this;
    }

    public TabControlBuilder CanRemoveTabs(bool value)
    {
        Control.CanRemoveTabs = value;
        return this;
    }

    public TabControlBuilder CanReorderTabs(bool value)
    {
        Control.CanReorderTabs = value;
        return this;
    }

    public TabControlBuilder CloseOnMiddleClick(bool value)
    {
        Control.CloseOnMiddleClick = value;
        return this;
    }

    public TabControlBuilder EnableKeyboardShortcuts(bool value)
    {
        Control.EnableKeyboardShortcuts = value;
        return this;
    }

    public TabControlBuilder ActivationMode(TabActivationMode mode)
    {
        Control.ActivationMode = mode;
        return this;
    }

    public TabControlBuilder ContentAnimation(TabContentAnimation animation)
    {
        Control.ContentAnimation = animation;
        return this;
    }

    public TabControlBuilder ContentAnimation(TabContentAnimation animation, TimeSpan duration)
    {
        Control.ContentAnimation = animation;
        Control.ContentAnimationDuration = duration;
        return this;
    }

    public TabControlBuilder Tab(string header, Control content)
    {
        Control.AddTab(new TabItem(header, content));
        return this;
    }

    public TabControlBuilder Tab(string header, Func<Control> contentFactory)
    {
        Control.AddTab(new TabItem(header, contentFactory));
        return this;
    }

    public TabControlBuilder Tab(string header, Action<TabItemBuilder> configure)
    {
        var b = new TabItemBuilder().Header(header);
        configure(b);
        Control.AddTab(b.Build());
        return this;
    }

    public TabControlBuilder Tab(Action<TabItemBuilder> configure)
    {
        var b = new TabItemBuilder();
        configure(b);
        Control.AddTab(b.Build());
        return this;
    }

    public TabControlBuilder ActiveTab(int index)
    {
        Control.ActiveTabIndex = index;
        return this;
    }

    public TabControlBuilder OnActiveTabChanged(Action<int> handler)
    {
        Control.ActiveTabChanged += handler;
        return this;
    }

    public TabControlBuilder OnTabAdded(Action<TabItem> handler)
    {
        Control.TabAdded += handler;
        return this;
    }

    public TabControlBuilder OnTabRemoved(Action<TabItem> handler)
    {
        Control.TabRemoved += handler;
        return this;
    }

    public TabControlBuilder OnTabReordered(Action<TabItem, int, int> handler)
    {
        Control.TabReordered += handler;
        return this;
    }

    public TabControlBuilder OnTabClosing(Action<TabClosingEventArgs> handler)
    {
        Control.TabClosing += handler;
        return this;
    }

    public TabControlBuilder OnTabClosed(Action<TabItem> handler)
    {
        Control.TabClosed += handler;
        return this;
    }
}
