namespace Darkraise.Win32UI.Builder;

using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="TextBox"/>.</summary>
public class TextBoxBuilder : ViewBuilder<TextBox, TextBoxBuilder>
{
    public TextBoxBuilder()
        : base(new TextBox()) { }

    /// <summary>Sets the placeholder text shown while the input is empty.</summary>
    public TextBoxBuilder Placeholder(string p)
    {
        Control.Placeholder = p;
        return this;
    }

    /// <summary>Limits the number of characters that can be entered.</summary>
    public TextBoxBuilder MaxLength(int m)
    {
        Control.MaxLength = m;
        return this;
    }

    /// <summary>Masks the input for password entry.</summary>
    public TextBoxBuilder Password()
    {
        Control.IsPassword = true;
        return this;
    }

    /// <summary>Makes the input read-only.</summary>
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
