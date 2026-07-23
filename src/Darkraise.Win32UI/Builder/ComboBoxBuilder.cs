namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="ComboBox"/>.</summary>
public class ComboBoxBuilder : ViewBuilder<ComboBox, ComboBoxBuilder>
{
    public ComboBoxBuilder()
        : base(new ComboBox()) { }

    /// <summary>Adds the given strings to the item list.</summary>
    public ComboBoxBuilder Items(params string[] items)
    {
        foreach (var item in items)
            Control.Items.Add(item);
        return this;
    }

    /// <summary>Sets the placeholder shown while nothing is selected.</summary>
    public ComboBoxBuilder Placeholder(string placeholder)
    {
        Control.Placeholder = placeholder;
        return this;
    }

    /// <summary>Sets the rows shown before the dropdown caps its height and scrolls.</summary>
    public ComboBoxBuilder MaxVisibleItems(int count)
    {
        Control.MaxVisibleItems = count;
        return this;
    }

    /// <summary>Sets the initially selected item index.</summary>
    public ComboBoxBuilder SelectedIndex(int index)
    {
        Control.SelectedIndex = index;
        return this;
    }

    /// <summary>Invokes the handler with the new index when the selection changes.</summary>
    public ComboBoxBuilder OnSelectionChanged(Action<int> handler)
    {
        Control.SelectionChanged += handler;
        return this;
    }
}
