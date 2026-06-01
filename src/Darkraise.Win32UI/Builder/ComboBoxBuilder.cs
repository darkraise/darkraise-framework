namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public class ComboBoxBuilder : ViewBuilder<ComboBox, ComboBoxBuilder>
{
    public ComboBoxBuilder()
        : base(new ComboBox()) { }

    public ComboBoxBuilder Items(params string[] items)
    {
        foreach (var item in items)
            Control.Items.Add(item);
        return this;
    }

    public ComboBoxBuilder Placeholder(string placeholder)
    {
        Control.Placeholder = placeholder;
        return this;
    }

    public ComboBoxBuilder SelectedIndex(int index)
    {
        Control.SelectedIndex = index;
        return this;
    }

    public ComboBoxBuilder OnSelectionChanged(Action<int> handler)
    {
        Control.SelectionChanged += handler;
        return this;
    }
}
