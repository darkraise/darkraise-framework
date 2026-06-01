namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public class MultiSelectBuilder : ViewBuilder<MultiSelect, MultiSelectBuilder>
{
    public MultiSelectBuilder()
        : base(new MultiSelect()) { }

    public MultiSelectBuilder Items(params string[] items)
    {
        foreach (var item in items)
            Control.Items.Add(item);
        return this;
    }

    public MultiSelectBuilder Placeholder(string placeholder)
    {
        Control.Placeholder = placeholder;
        return this;
    }

    public MultiSelectBuilder Selected(params int[] indices)
    {
        foreach (var i in indices)
            Control.Select(i);
        return this;
    }

    public MultiSelectBuilder OnSelectionChanged(Action<IReadOnlySet<int>> handler)
    {
        Control.SelectionChanged += handler;
        return this;
    }
}
