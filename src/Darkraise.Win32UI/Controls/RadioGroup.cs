namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Vertical group of <see cref="RadioButton"/>s sharing a single
/// selection — mirrors the web template's <c>&lt;RadioGroup&gt;</c>.
/// Auto-wires each child's <see cref="RadioButton.Click"/> so picking
/// one deselects the rest.
/// </summary>
public class RadioGroup : Panel
{
    public RadioGroup()
    {
        Padding = new Padding(0);
        Layout = new StackLayout(Orientation.Vertical, 6);
    }

    public string SelectedValue { get; private set; } = "";
    public event System.Action<string>? SelectionChanged;

    /// <summary>
    /// Append a labelled option. The first <c>AddOption</c> call with
    /// <paramref name="value"/> matching <see cref="SelectedValue"/>
    /// pre-checks that button.
    /// </summary>
    public RadioGroup AddOption(string label, string value)
    {
        var btn = new RadioButton { Text = label };
        btn.IsSelected = value == SelectedValue;
        btn.Click += () =>
        {
            SelectedValue = value;
            foreach (var c in Children)
                if (c is RadioButton rb)
                    rb.IsSelected = ReferenceEquals(rb, btn);
            SelectionChanged?.Invoke(value);
        };
        Add(btn);
        return this;
    }
}
