namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Animation;

/// <summary>Fluent builder for <see cref="TabControl"/>.</summary>
public sealed class TabControlBuilder : ViewBuilder<TabControl, TabControlBuilder>
{
    public TabControlBuilder()
        : base(new TabControl()) { }

    /// <summary>Sets which edge the tab strip sits on.</summary>
    public TabControlBuilder Position(TabPosition position)
    {
        Control.Position = position;
        return this;
    }

    /// <summary>Sets the tab strip visual variant.</summary>
    public TabControlBuilder Variant(TabVariant variant)
    {
        Control.Variant = variant;
        return this;
    }

    /// <summary>Sets how tab widths are computed, with min/max bounds and the width used in fixed mode.</summary>
    public TabControlBuilder Sizing(TabSizing sizing, int min = 80, int max = 240, int fixedWidth = 160)
    {
        Control.Sizing = sizing;
        Control.MinTabWidth = min;
        Control.MaxTabWidth = max;
        Control.FixedTabWidth = fixedWidth;
        return this;
    }

    /// <summary>Sets what happens when tabs exceed the strip width (scroll buttons or an overflow menu).</summary>
    public TabControlBuilder OverflowMode(TabOverflowMode mode)
    {
        Control.OverflowMode = mode;
        return this;
    }

    /// <summary>Shows an add-tab button.</summary>
    public TabControlBuilder CanAddTabs(bool value)
    {
        Control.CanAddTabs = value;
        return this;
    }

    /// <summary>Shows close buttons on tabs.</summary>
    public TabControlBuilder CanRemoveTabs(bool value)
    {
        Control.CanRemoveTabs = value;
        return this;
    }

    /// <summary>Allows reordering tabs by dragging.</summary>
    public TabControlBuilder CanReorderTabs(bool value)
    {
        Control.CanReorderTabs = value;
        return this;
    }

    /// <summary>Closes a tab on middle mouse click.</summary>
    public TabControlBuilder CloseOnMiddleClick(bool value)
    {
        Control.CloseOnMiddleClick = value;
        return this;
    }

    /// <summary>Enables tab navigation keyboard shortcuts.</summary>
    public TabControlBuilder EnableKeyboardShortcuts(bool value)
    {
        Control.EnableKeyboardShortcuts = value;
        return this;
    }

    /// <summary>Sets when keyboard navigation activates the focused tab.</summary>
    public TabControlBuilder ActivationMode(TabActivationMode mode)
    {
        Control.ActivationMode = mode;
        return this;
    }

    /// <summary>Sets the animation played when switching tab content.</summary>
    public TabControlBuilder ContentAnimation(TabContentAnimation animation)
    {
        Control.ContentAnimation = animation;
        return this;
    }

    /// <summary>Sets the content-switch animation and its duration.</summary>
    public TabControlBuilder ContentAnimation(TabContentAnimation animation, TimeSpan duration)
    {
        Control.ContentAnimation = animation;
        Control.ContentAnimationDuration = duration;
        return this;
    }

    /// <summary>Adds a tab with the given header and content.</summary>
    public TabControlBuilder Tab(string header, Control content)
    {
        Control.AddTab(new TabItem(header, content));
        return this;
    }

    /// <summary>Adds a tab whose content is created lazily on first activation.</summary>
    public TabControlBuilder Tab(string header, Func<Control> contentFactory)
    {
        Control.AddTab(new TabItem(header, contentFactory));
        return this;
    }

    /// <summary>Adds a tab configured through a <see cref="TabItemBuilder"/>.</summary>
    public TabControlBuilder Tab(string header, Action<TabItemBuilder> configure)
    {
        var b = new TabItemBuilder().Header(header);
        configure(b);
        Control.AddTab(b.Build());
        return this;
    }

    /// <summary>Adds a tab configured through a <see cref="TabItemBuilder"/>.</summary>
    public TabControlBuilder Tab(Action<TabItemBuilder> configure)
    {
        var b = new TabItemBuilder();
        configure(b);
        Control.AddTab(b.Build());
        return this;
    }

    /// <summary>Sets the initially active tab index.</summary>
    public TabControlBuilder ActiveTab(int index)
    {
        Control.ActiveTabIndex = index;
        return this;
    }

    /// <summary>Invokes the handler with the new index when the active tab changes.</summary>
    public TabControlBuilder OnActiveTabChanged(Action<int> handler)
    {
        Control.ActiveTabChanged += handler;
        return this;
    }

    /// <summary>Invokes the handler when a tab is added.</summary>
    public TabControlBuilder OnTabAdded(Action<TabItem> handler)
    {
        Control.TabAdded += handler;
        return this;
    }

    /// <summary>Invokes the handler when a tab is removed.</summary>
    public TabControlBuilder OnTabRemoved(Action<TabItem> handler)
    {
        Control.TabRemoved += handler;
        return this;
    }

    /// <summary>Invokes the handler with (tab, old index, new index) after a drag reorder.</summary>
    public TabControlBuilder OnTabReordered(Action<TabItem, int, int> handler)
    {
        Control.TabReordered += handler;
        return this;
    }

    /// <summary>Handles the pre-close event; the args allow cancelling the close.</summary>
    public TabControlBuilder OnTabClosing(Action<TabClosingEventArgs> handler)
    {
        Control.TabClosing += handler;
        return this;
    }

    /// <summary>Invokes the handler after a tab has been closed.</summary>
    public TabControlBuilder OnTabClosed(Action<TabItem> handler)
    {
        Control.TabClosed += handler;
        return this;
    }
}
