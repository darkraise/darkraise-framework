namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

/// <summary>Fluent builder for <see cref="ListBox"/>.</summary>
public class ListBoxBuilder : ViewBuilder<ListBox, ListBoxBuilder>
{
    public ListBoxBuilder()
        : base(new ListBox()) { }

    /// <summary>Adds the given strings to the item list.</summary>
    public ListBoxBuilder Items(params string[] items)
    {
        foreach (var item in items)
            Control.Items.Add(item);
        return this;
    }

    /// <summary>Sets the initially selected item index.</summary>
    public ListBoxBuilder SelectedIndex(int index)
    {
        Control.SelectedIndex = index;
        return this;
    }

    /// <summary>Sets the selection mode (single or multiple).</summary>
    public ListBoxBuilder SelectionMode(ListSelectionMode mode)
    {
        Control.SelectionMode = mode;
        return this;
    }

    /// <summary>Lets typing jump to the next row whose text starts with what was typed.</summary>
    public ListBoxBuilder TypeAhead(bool enabled = true)
    {
        Control.TypeAhead = enabled;
        return this;
    }

    /// <summary>Sets the item row height in pixels.</summary>
    public ListBoxBuilder ItemHeight(int height)
    {
        Control.ItemHeight = height;
        return this;
    }

    /// <summary>Sets a custom paint callback for each item row.</summary>
    public ListBoxBuilder ItemTemplate(Action<IDrawingContext, ListBoxItemContext> template)
    {
        Control.ItemTemplate = template;
        return this;
    }

    /// <summary>Invokes the handler with the new index when the selection changes.</summary>
    public ListBoxBuilder OnSelectionChanged(Action<int> handler)
    {
        Control.SelectionChanged += handler;
        return this;
    }

    /// <summary>Invokes the handler with (item index, action id) when a registered action region is clicked.</summary>
    public ListBoxBuilder OnItemAction(Action<int, string> handler)
    {
        Control.ItemAction += handler;
        return this;
    }
}
