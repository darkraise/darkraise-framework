namespace Darkraise.Win32UI.Builder;

using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;

public class TextBoxBuilder : ViewBuilder<TextBox, TextBoxBuilder>
{
    public TextBoxBuilder()
        : base(new TextBox()) { }

    public TextBoxBuilder Placeholder(string p)
    {
        Control.Placeholder = p;
        return this;
    }

    public TextBoxBuilder MaxLength(int m)
    {
        Control.MaxLength = m;
        return this;
    }

    public TextBoxBuilder Password()
    {
        Control.IsPassword = true;
        return this;
    }

    public TextBoxBuilder ReadOnly()
    {
        Control.IsReadOnly = true;
        return this;
    }

    /// <summary>Two-way text binding.</summary>
    public TextBoxBuilder Bind<TSource>(TSource source, Expression<Func<TSource, string>> prop)
        where TSource : INotifyPropertyChanged
    {
        Control.Bind(source, prop);
        return this;
    }
}
