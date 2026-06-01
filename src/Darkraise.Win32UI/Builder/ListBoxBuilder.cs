namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

public class ListBoxBuilder : ViewBuilder<ListBox, ListBoxBuilder>
{
    public ListBoxBuilder()
        : base(new ListBox()) { }

    public ListBoxBuilder Items(params string[] items)
    {
        foreach (var item in items)
            Control.Items.Add(item);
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

    public ListBoxBuilder ItemHeight(int height)
    {
        Control.ItemHeight = height;
        return this;
    }

    public ListBoxBuilder ItemTemplate(Action<IDrawingContext, ListBoxItemContext> template)
    {
        Control.ItemTemplate = template;
        return this;
    }

    public ListBoxBuilder OnSelectionChanged(Action<int> handler)
    {
        Control.SelectionChanged += handler;
        return this;
    }

    public ListBoxBuilder OnItemAction(Action<int, string> handler)
    {
        Control.ItemAction += handler;
        return this;
    }
}
