namespace Darkraise.Win32UI.Builder;

using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="CheckBox"/>.</summary>
public class CheckBoxBuilder : ViewBuilder<CheckBox, CheckBoxBuilder>
{
    public CheckBoxBuilder(string text = "")
        : base(new CheckBox { Text = text }) { }

    /// <summary>Sets the check indicator size in pixels. Wins over the <see cref="Size(ControlSize)"/> ramp.</summary>
    public CheckBoxBuilder Size(int indicatorSize)
    {
        Control.IndicatorSize = indicatorSize;
        return this;
    }

    /// <summary>Sets the size ramp step (Sm, Md, Lg). Defaults to <see cref="ControlSize.Md"/>.</summary>
    public CheckBoxBuilder Size(ControlSize size)
    {
        Control.Size = size;
        return this;
    }

    /// <summary>Sets the gap between the indicator and the label.</summary>
    public CheckBoxBuilder Gap(int gap)
    {
        Control.IndicatorGap = gap;
        return this;
    }

    /// <summary>Two-way bool binding for IsChecked.</summary>
    public CheckBoxBuilder Bind<TSource>(TSource source, Expression<Func<TSource, bool>> prop)
        where TSource : INotifyPropertyChanged
    {
        Control.Bind(source, prop);
        return this;
    }
}
