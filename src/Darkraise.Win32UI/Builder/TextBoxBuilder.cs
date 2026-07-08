namespace Darkraise.Win32UI.Builder;

using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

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

    /// <summary>Adds a leading control, upgrading this into an <see cref="AdornedInput"/>.</summary>
    public AdornedInputBuilder Prefix(Control control) => Adorn().Prefix(control);

    /// <summary>Adds a trailing control, upgrading this into an <see cref="AdornedInput"/>.</summary>
    public AdornedInputBuilder Suffix(Control control) => Adorn().Suffix(control);

    /// <summary>Adds a muted 16px leading glyph (the search-icon affordance), upgrading to an <see cref="AdornedInput"/>.</summary>
    public AdornedInputBuilder LeadingIcon(IconKind kind) => Adorn().LeadingIcon(kind);

    /// <summary>Adds a muted 16px trailing glyph, upgrading to an <see cref="AdornedInput"/>.</summary>
    public AdornedInputBuilder TrailingIcon(IconKind kind) => Adorn().TrailingIcon(kind);

    private AdornedInputBuilder? _adorned;

    private AdornedInputBuilder Adorn() => _adorned ??= new(new AdornedInput(Control));
}
