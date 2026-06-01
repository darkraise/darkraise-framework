namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class SegmentedControlBuilder : ViewBuilder<SegmentedControl, SegmentedControlBuilder>
{
    public SegmentedControlBuilder()
        : base(new SegmentedControl()) { }

    public SegmentedControlBuilder Items(params string[] items)
    {
        foreach (var item in items)
            Control.AddItem(item);
        return this;
    }

    public SegmentedControlBuilder Item(string text, IconKind? icon = null)
    {
        Control.AddItem(text, icon);
        return this;
    }

    public SegmentedControlBuilder SelectedIndex(int index)
    {
        Control.SelectedIndex = index;
        return this;
    }

    public SegmentedControlBuilder Filled()
    {
        Control.Variant = SegmentedVariant.Filled;
        return this;
    }

    public SegmentedControlBuilder Outlined()
    {
        Control.Variant = SegmentedVariant.Outlined;
        return this;
    }

    public SegmentedControlBuilder Size(FontSize size)
    {
        Control.SizeVariant = size;
        return this;
    }

    public SegmentedControlBuilder Horizontal()
    {
        Control.Orientation = Orientation.Horizontal;
        return this;
    }

    public SegmentedControlBuilder Vertical()
    {
        Control.Orientation = Orientation.Vertical;
        return this;
    }

    public SegmentedControlBuilder OnSelectionChanged(Action<int> handler)
    {
        Control.SelectionChanged += handler;
        return this;
    }
}
