namespace Darkraise.Win32UI.Builder;

using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Base builder with common fluent methods. TBuilder is the concrete builder (CRTP).
/// </summary>
public abstract class ViewBuilder<TControl, TBuilder>
    where TControl : Control
    where TBuilder : ViewBuilder<TControl, TBuilder>
{
    protected TControl Control { get; }

    protected ViewBuilder(TControl control) => Control = control;

    public static implicit operator Control(ViewBuilder<TControl, TBuilder> builder) => builder.Build();

    public TControl Build() => Control;

    // ── Geometry ──

    public TBuilder Width(int w)
    {
        Control.Width = w;
        return (TBuilder)this;
    }

    public TBuilder Height(int h)
    {
        Control.Height = h;
        return (TBuilder)this;
    }

    public TBuilder Margin(int all)
    {
        Control.Margin = new Margin(all);
        return (TBuilder)this;
    }

    public TBuilder Margin(int h, int v)
    {
        Control.Margin = new Margin(h, v);
        return (TBuilder)this;
    }

    public TBuilder Margin(int l, int t, int r, int b)
    {
        Control.Margin = new Margin(l, t, r, b);
        return (TBuilder)this;
    }

    public TBuilder Padding(int all)
    {
        Control.Padding = new Padding(all);
        return (TBuilder)this;
    }

    public TBuilder Padding(int h, int v)
    {
        Control.Padding = new Padding(h, v);
        return (TBuilder)this;
    }

    // ── Identity / State ──

    public TBuilder Name(string name)
    {
        Control.Name = name;
        return (TBuilder)this;
    }

    public TBuilder Visible(bool v)
    {
        Control.Visible = v;
        return (TBuilder)this;
    }

    public TBuilder Enabled(bool e)
    {
        Control.Enabled = e;
        return (TBuilder)this;
    }

    // ── Binding ──

    public TBuilder Bind<TSource, TProp>(TSource source, Expression<Func<TSource, TProp>> prop, Action<TProp> apply)
        where TSource : INotifyPropertyChanged
    {
        Control.Bind(source, prop, apply);
        return (TBuilder)this;
    }

    public TBuilder BindVisibility<TSource>(TSource source, Expression<Func<TSource, bool>> prop)
        where TSource : INotifyPropertyChanged
    {
        Control.BindVisibility(source, prop);
        return (TBuilder)this;
    }
}
