namespace Darkraise.Win32UI.Builder;

using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="ToggleSwitch"/>.</summary>
public class ToggleSwitchBuilder : ViewBuilder<ToggleSwitch, ToggleSwitchBuilder>
{
    public ToggleSwitchBuilder()
        : base(new ToggleSwitch()) { }

    /// <summary>Sets the text label rendered next to the switch.</summary>
    public ToggleSwitchBuilder Label(string label)
    {
        Control.Label = label;
        return this;
    }

    /// <summary>Sets the initial on/off state.</summary>
    public ToggleSwitchBuilder IsOn(bool on)
    {
        Control.IsOn = on;
        return this;
    }

    /// <summary>Sets the size ramp step (Sm, Md, Lg). Defaults to <see cref="ControlSize.Md"/>.</summary>
    public ToggleSwitchBuilder Size(ControlSize size)
    {
        Control.Size = size;
        return this;
    }

    /// <summary>Sets the track/stroke chrome variant. Defaults to <see cref="ToggleSwitchVariant.Filled"/>.</summary>
    public ToggleSwitchBuilder Variant(ToggleSwitchVariant variant)
    {
        Control.Variant = variant;
        return this;
    }

    /// <summary>Invokes the handler with the new state when the switch is toggled.</summary>
    public ToggleSwitchBuilder OnIsOnChanged(Action<bool> handler)
    {
        Control.IsOnChanged += handler;
        return this;
    }

    /// <summary>Two-way bool binding for IsOn.</summary>
    public ToggleSwitchBuilder Bind<TSource>(TSource source, Expression<Func<TSource, bool>> prop)
        where TSource : INotifyPropertyChanged
    {
        var binding = new Binding<TSource, bool>(source, prop, value => Control.IsOn = value, null, BindingMode.TwoWay);
        Control.IsOnChanged += value => binding.UpdateSource(value);
        return this;
    }
}
