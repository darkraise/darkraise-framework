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

    /// <summary>Sets the check indicator size in pixels.</summary>
    public CheckBoxBuilder Size(int indicatorSize)
    {
        Control.IndicatorSize = indicatorSize;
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
