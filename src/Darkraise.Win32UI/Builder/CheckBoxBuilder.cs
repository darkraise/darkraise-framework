namespace Darkraise.Win32UI.Builder;

using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;

public class CheckBoxBuilder : ViewBuilder<CheckBox, CheckBoxBuilder>
{
    public CheckBoxBuilder(string text = "") : base(new CheckBox { Text = text }) { }

    /// <summary>Two-way bool binding for IsChecked.</summary>
    public CheckBoxBuilder Bind<TSource>(TSource source, Expression<Func<TSource, bool>> prop)
        where TSource : INotifyPropertyChanged
    {
        Control.Bind(source, prop);
        return this;
    }
}
