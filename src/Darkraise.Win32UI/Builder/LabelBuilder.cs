namespace Darkraise.Win32UI.Builder;

using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

public class LabelBuilder : ViewBuilder<Label, LabelBuilder>
{
    public LabelBuilder(string text = "")
        : base(new Label { Text = text }) { }

    public LabelBuilder FontSize(FontSize size)
    {
        Control.FontSizeKind = size;
        return this;
    }

    public LabelBuilder Bold()
    {
        Control.FontWeight = 700;
        return this;
    }

    public LabelBuilder Medium()
    {
        Control.FontWeight = 500;
        return this;
    }

    public LabelBuilder Muted()
    {
        Control.TextColor = ThemeColor.Muted;
        return this;
    }

    public LabelBuilder Color(ThemeColor c)
    {
        Control.TextColor = c;
        return this;
    }

    public LabelBuilder Wrap(bool w = true)
    {
        Control.Wrap = w;
        return this;
    }

    public LabelBuilder Center()
    {
        Control.HAlign = 1;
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
