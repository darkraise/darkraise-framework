namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="MultiSelect"/>.</summary>
public class MultiSelectBuilder : ViewBuilder<MultiSelect, MultiSelectBuilder>
{
    public MultiSelectBuilder()
        : base(new MultiSelect()) { }

    /// <summary>Adds the given strings to the item list.</summary>
    public MultiSelectBuilder Items(params string[] items)
    {
        foreach (var item in items)
            Control.Items.Add(item);
        return this;
    }

    /// <summary>Sets the placeholder shown while nothing is selected.</summary>
    public MultiSelectBuilder Placeholder(string placeholder)
    {
        Control.Placeholder = placeholder;
        return this;
    }

    /// <summary>Sets the rows shown before the dropdown caps its height and scrolls.</summary>
    public MultiSelectBuilder MaxVisibleItems(int count)
    {
        Control.MaxVisibleItems = count;
        return this;
    }

    /// <summary>Pre-selects the items at the given indices.</summary>
    public MultiSelectBuilder Selected(params int[] indices)
    {
        foreach (var i in indices)
            Control.Select(i);
        return this;
    }

    /// <summary>Invokes the handler with the set of selected indices on every change.</summary>
    public MultiSelectBuilder OnSelectionChanged(Action<IReadOnlySet<int>> handler)
    {
        Control.SelectionChanged += handler;
        return this;
    }
}
