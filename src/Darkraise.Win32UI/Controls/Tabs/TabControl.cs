namespace Darkraise.Win32UI.Controls.Tabs;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs.Animation;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public class TabControl : ContainerControl
{
    private readonly TabCollection _tabs = new();
    private int _activeTabIndex = -1;
    private Control? _activeContent;

    public TabControl()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;

        _tabs.ItemAdded += OnItemAdded;
        _tabs.ItemRemoved += OnItemRemoved;
        _tabs.ItemMoved += OnItemMoved;
    }

    public IReadOnlyList<TabItem> Tabs => _tabs;

    public int ActiveTabIndex
    {
        get => _activeTabIndex;
        set
        {
            if (value == _activeTabIndex) return;

            if (value == -1)
            {
                if (_tabs.Count != 0)
                    throw new ArgumentOutOfRangeException(nameof(value),
                        "ActiveTabIndex = -1 is only valid when there are no tabs.");
            }
            else if (value < 0 || value >= _tabs.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            _activeTabIndex = value;
            SwapActiveContent();
            ActiveTabChanged?.Invoke(_activeTabIndex);
            Invalidate();
        }
    }

    public TabItem? ActiveTab => _activeTabIndex >= 0 && _activeTabIndex < _tabs.Count
        ? _tabs[_activeTabIndex]
        : null;

    public TabPosition Position { get; set; } = TabPosition.Top;
    public TabVariant Variant { get; set; } = TabVariant.Elevated;
    public TabSizing Sizing { get; set; } = TabSizing.AutoWithMinMax;
    public int MinTabWidth { get; set; } = 80;
    public int MaxTabWidth { get; set; } = 240;
    public int FixedTabWidth { get; set; } = 160;
    public TabOverflowMode OverflowMode { get; set; } = TabOverflowMode.Scroll;
    public bool CanAddTabs { get; set; } = true;
    public bool CanRemoveTabs { get; set; } = true;
    public bool CanReorderTabs { get; set; } = true;
    public bool CloseOnMiddleClick { get; set; } = true;
    public bool EnableKeyboardShortcuts { get; set; } = true;
    public TabActivationMode ActivationMode { get; set; } = TabActivationMode.Automatic;
    public TabContentAnimation ContentAnimation { get; set; } = TabContentAnimation.Fade;
    public TimeSpan ContentAnimationDuration { get; set; } = TimeSpan.FromMilliseconds(150);

    public event Action<int>? ActiveTabChanged;
    public event Action<TabItem>? TabAdded;
    public event Action<TabItem>? TabRemoved;
    public event Action<TabItem, int, int>? TabReordered;
    public event Action<TabClosingEventArgs>? TabClosing;
    public event Action<TabItem>? TabClosed;

    public void AddTab(TabItem tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (!CanAddTabs) return;
        _tabs.Add(tab);
    }

    public bool RemoveTab(TabItem tab)
    {
        if (!CanRemoveTabs) return false;
        return _tabs.Remove(tab);
    }

    public bool RemoveTabAt(int index)
    {
        if (!CanRemoveTabs) return false;
        if (index < 0 || index >= _tabs.Count) return false;
        _tabs.RemoveAt(index);
        return true;
    }

    public void MoveTab(int fromIndex, int toIndex)
    {
        if (!CanReorderTabs)
            throw new InvalidOperationException("Tab reordering is disabled (CanReorderTabs = false).");
        _tabs.Move(fromIndex, toIndex);
    }

    public bool RequestCloseTab(int index)
    {
        if (!CanRemoveTabs) return false;
        if (index < 0 || index >= _tabs.Count) return false;

        var tab = _tabs[index];
        var args = new TabClosingEventArgs { Tab = tab, Index = index };

        try
        {
            TabClosing?.Invoke(args);
        }
        catch
        {
            // Buggy handler is treated as a veto so work isn't silently lost.
            return false;
        }

        if (args.Cancel) return false;

        _tabs.RemoveAt(index);
        TabClosed?.Invoke(tab);
        return true;
    }

    private void OnItemAdded(TabItem tab)
    {
        TabAdded?.Invoke(tab);
        if (_tabs.Count == 1)
            ActiveTabIndex = 0;
        Invalidate();
    }

    private void OnItemRemoved(TabItem tab, int index)
    {
        if (_tabs.Count == 0)
        {
            _activeTabIndex = -1;
            SwapActiveContent();
            ActiveTabChanged?.Invoke(-1);
        }
        else if (index < _activeTabIndex)
        {
            _activeTabIndex--;
            SwapActiveContent();
            ActiveTabChanged?.Invoke(_activeTabIndex);
        }
        else if (index == _activeTabIndex)
        {
            int newIndex = Math.Min(_activeTabIndex, _tabs.Count - 1);
            _activeTabIndex = newIndex;
            SwapActiveContent();
            ActiveTabChanged?.Invoke(newIndex);
        }

        TabRemoved?.Invoke(tab);
        Invalidate();
    }

    private void OnItemMoved(TabItem tab, int from, int to)
    {
        if (_activeTabIndex == from) _activeTabIndex = to;
        else if (from < _activeTabIndex && to >= _activeTabIndex) _activeTabIndex--;
        else if (from > _activeTabIndex && to <= _activeTabIndex) _activeTabIndex++;

        TabReordered?.Invoke(tab, from, to);
        Invalidate();
    }

    private void SwapActiveContent()
    {
        if (_activeContent is not null)
        {
            Remove(_activeContent);
            _activeContent = null;
        }

        if (_activeTabIndex < 0 || _activeTabIndex >= _tabs.Count) return;

        var tab = _tabs[_activeTabIndex];
        var content = tab.Content;
        if (content is null && tab.ContentFactory is not null)
        {
            try
            {
                content = tab.ContentFactory.Invoke();
            }
            catch
            {
                return;
            }
        }

        if (content is null) return;
        _activeContent = content;
        Add(_activeContent);
    }

    protected override string GetWindowClassName() => "DarkraiseTabControl";

    protected override BoxStyle ComputeBoxStyle() => new() { Background = Tokens.Background };

    public override Color GetPaintedBackground() => Tokens.Background;
}
