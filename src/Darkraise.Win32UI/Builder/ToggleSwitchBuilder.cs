namespace Darkraise.Win32UI.Builder;

using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;

public class ToggleSwitchBuilder : ViewBuilder<ToggleSwitch, ToggleSwitchBuilder>
{
    public ToggleSwitchBuilder()
        : base(new ToggleSwitch()) { }

    public ToggleSwitchBuilder Label(string label)
    {
        Control.Label = label;
        return this;
    }

    public ToggleSwitchBuilder IsOn(bool on)
    {
        Control.IsOn = on;
        return this;
    }

    public ToggleSwitchBuilder OnToggled(Action<bool> handler)
    {
        Control.Toggled += handler;
        return this;
    }

    public ToggleSwitchBuilder Bind<TSource>(TSource source, Expression<Func<TSource, bool>> prop)
        where TSource : INotifyPropertyChanged
    {
        var binding = new Binding<TSource, bool>(source, prop, value => Control.IsOn = value, null, BindingMode.TwoWay);
        Control.Toggled += value => binding.UpdateSource(value);
        return this;
    }
}
