namespace Darkraise.Win32UI.Builder;

using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Base builder with common fluent methods. TBuilder is the concrete builder (CRTP).
/// </summary>
public abstract partial class ViewBuilder<TControl, TBuilder>
    where TControl : Control
    where TBuilder : ViewBuilder<TControl, TBuilder>
{
    protected TControl Control { get; }

    protected ViewBuilder(TControl control) => Control = control;

    /// <summary>Implicitly unwraps the built control so builders can be passed wherever a control is expected.</summary>
    public static implicit operator Control(ViewBuilder<TControl, TBuilder> builder) => builder.Build();

    /// <summary>Returns the configured control.</summary>
    public TControl Build() => Control;

    // ── Geometry ──

    /// <summary>Sets an explicit width in pixels.</summary>
    public TBuilder Width(int w)
    {
        Control.Width = w;
        return (TBuilder)this;
    }

    /// <summary>Sets an explicit height in pixels.</summary>
    public TBuilder Height(int h)
    {
        Control.Height = h;
        return (TBuilder)this;
    }

    /// <summary>Sets a uniform outer margin on all four sides.</summary>
    public TBuilder Margin(int all)
    {
        Control.Margin = new Margin(all);
        return (TBuilder)this;
    }

    /// <summary>Sets horizontal (left/right) and vertical (top/bottom) outer margins.</summary>
    public TBuilder Margin(int h, int v)
    {
        Control.Margin = new Margin(h, v);
        return (TBuilder)this;
    }

    /// <summary>Sets the outer margin per side (left, top, right, bottom).</summary>
    public TBuilder Margin(int l, int t, int r, int b)
    {
        Control.Margin = new Margin(l, t, r, b);
        return (TBuilder)this;
    }

    /// <summary>Sets a uniform inner padding on all four sides.</summary>
    public TBuilder Padding(int all)
    {
        Control.Padding = new Padding(all);
        return (TBuilder)this;
    }

    /// <summary>Sets horizontal (left/right) and vertical (top/bottom) inner padding.</summary>
    public TBuilder Padding(int h, int v)
    {
        Control.Padding = new Padding(h, v);
        return (TBuilder)this;
    }

    /// <summary>Sets the inner padding to the given value.</summary>
    public TBuilder Padding(Padding padding)
    {
        Control.Padding = padding;
        return (TBuilder)this;
    }

    // ── Identity / State ──

    /// <summary>Assigns a name for lookup and diagnostics.</summary>
    public TBuilder Name(string name)
    {
        Control.Name = name;
        return (TBuilder)this;
    }

    /// <summary>Sets the name UI Automation reports, in place of the control's own text.</summary>
    public TBuilder AutomationName(string name)
    {
        Control.AutomationName = name;
        return (TBuilder)this;
    }

    /// <summary>Sets the id UI Automation reports, for test tools to find the control by.</summary>
    public TBuilder AutomationId(string id)
    {
        Control.AutomationId = id;
        return (TBuilder)this;
    }

    /// <summary>Sets whether the control is visible.</summary>
    public TBuilder Visible(bool v)
    {
        Control.Visible = v;
        return (TBuilder)this;
    }

    /// <summary>Sets whether the control is enabled for user interaction.</summary>
    public TBuilder Enabled(bool e)
    {
        Control.Enabled = e;
        return (TBuilder)this;
    }

    // ── Binding ──

    /// <summary>One-way binding: applies the source property via <paramref name="apply"/> on every change.</summary>
    public TBuilder Bind<TSource, TProp>(TSource source, Expression<Func<TSource, TProp>> prop, Action<TProp> apply)
        where TSource : INotifyPropertyChanged
    {
        Control.Bind(source, prop, apply);
        return (TBuilder)this;
    }

    /// <summary>Binds the control's visibility to a boolean source property.</summary>
    public TBuilder BindVisibility<TSource>(TSource source, Expression<Func<TSource, bool>> prop)
        where TSource : INotifyPropertyChanged
    {
        Control.BindVisibility(source, prop);
        return (TBuilder)this;
    }
}
