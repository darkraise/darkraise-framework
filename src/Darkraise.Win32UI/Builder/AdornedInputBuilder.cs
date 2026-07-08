namespace Darkraise.Win32UI.Builder;

using System;
using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Fluent builder for <see cref="AdornedInput"/>. Reached by calling an affix method on
/// <see cref="TextBoxBuilder"/> (e.g. <c>View.TextBox().Prefix(...)</c>), which upgrades the
/// already-configured <see cref="TextBox"/> into an <see cref="AdornedInput"/>.
/// </summary>
public class AdornedInputBuilder : ViewBuilder<AdornedInput, AdornedInputBuilder>
{
    public AdornedInputBuilder(AdornedInput control)
        : base(control) { }

    /// <summary>Sets the leading control (docked left).</summary>
    public AdornedInputBuilder Prefix(Control control)
    {
        Control.Prefix = control;
        return this;
    }

    /// <summary>Sets the trailing control (docked right).</summary>
    public AdornedInputBuilder Suffix(Control control)
    {
        Control.Suffix = control;
        return this;
    }

    /// <summary>Sets a muted leading glyph (16px) — the common search-icon affordance.</summary>
    public AdornedInputBuilder LeadingIcon(IconKind kind) => Prefix(View.Icon(kind).Size(16).Color(ThemeColor.Muted));

    /// <summary>Sets a muted trailing glyph (16px).</summary>
    public AdornedInputBuilder TrailingIcon(IconKind kind) => Suffix(View.Icon(kind).Size(16).Color(ThemeColor.Muted));

    /// <summary>Sets the inner field's placeholder text.</summary>
    public AdornedInputBuilder Placeholder(string p)
    {
        Control.InputBox.Placeholder = p;
        return this;
    }

    /// <summary>Limits the inner field's character count.</summary>
    public AdornedInputBuilder MaxLength(int m)
    {
        Control.InputBox.MaxLength = m;
        return this;
    }

    /// <summary>Masks the inner field for password entry.</summary>
    public AdornedInputBuilder Password()
    {
        Control.InputBox.IsPassword = true;
        return this;
    }

    /// <summary>Makes the inner field read-only.</summary>
    public AdornedInputBuilder ReadOnly()
    {
        Control.InputBox.IsReadOnly = true;
        return this;
    }

    /// <summary>Two-way text binding on the inner field.</summary>
    public AdornedInputBuilder Bind<TSource>(TSource source, Expression<Func<TSource, string>> prop)
        where TSource : INotifyPropertyChanged
    {
        Control.InputBox.Bind(source, prop);
        return this;
    }
}
