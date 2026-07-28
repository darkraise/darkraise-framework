namespace Darkraise.Win32UI.Builder;

using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>Fluent builder for <see cref="Label"/>.</summary>
public class LabelBuilder : ViewBuilder<Label, LabelBuilder>
{
    public LabelBuilder(string text = "")
        : base(new Label { Text = text }) { }

    /// <summary>Sets the semantic font size (theme token, not raw pixels).</summary>
    public LabelBuilder FontSize(FontSize size)
    {
        Control.FontSizeKind = size;
        return this;
    }

    /// <summary>Sets the bold font weight token.</summary>
    public LabelBuilder Bold()
    {
        Control.FontWeight = ThemeManager.Current.FontWeightBold;
        return this;
    }

    /// <summary>Renders the text in the theme's monospace font family.</summary>
    public LabelBuilder Mono(bool mono = true)
    {
        Control.Mono = mono;
        return this;
    }

    /// <summary>Renders the text in the muted foreground color.</summary>
    public LabelBuilder Muted()
    {
        Control.TextColor = ThemeColor.Muted;
        return this;
    }

    /// <summary>Sets the text color from the theme palette.</summary>
    public LabelBuilder Color(ThemeColor c)
    {
        Control.TextColor = c;
        return this;
    }

    /// <summary>Enables word wrapping across multiple lines.</summary>
    public LabelBuilder Wrap(bool w = true)
    {
        Control.Wrap = w;
        return this;
    }

    /// <summary>Centers the text horizontally.</summary>
    public LabelBuilder Center()
    {
        Control.HAlign = 1;
        return this;
    }

    /// <summary>Centers the text vertically within the label's content box.</summary>
    public LabelBuilder VCenter()
    {
        Control.VAlign = 1;
        return this;
    }

    /// <summary>One-way text binding.</summary>
    public LabelBuilder Bind<TSource>(TSource source, Expression<Func<TSource, string>> prop)
        where TSource : INotifyPropertyChanged
    {
        Control.BindText(source, prop);
        return this;
    }
}
