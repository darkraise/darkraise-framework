namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public class ListBoxBuilder : ViewBuilder<ListBox, ListBoxBuilder>
{
    public ListBoxBuilder() : base(new ListBox()) { }

    public ListBoxBuilder Items(params string[] items)
    {
        foreach (var item in items) Control.Items.Add(item);
        return this;
    }

    public ListBoxBuilder SelectedIndex(int index)
    {
        Control.SelectedIndex = index;
        return this;
    }

    public ListBoxBuilder SelectionMode(ListSelectionMode mode)
    {
        Control.SelectionMode = mode;
        return this;
    }

    public ListBoxBuilder OnSelectionChanged(Action<int> handler)
    {
        Control.SelectionChanged += handler;
        return this;
    }
}
