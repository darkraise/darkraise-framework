namespace Darkraise.Win32UI.Builder;

using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>Fluent builder for <see cref="Slider"/>.</summary>
public class SliderBuilder : ViewBuilder<Slider, SliderBuilder>
{
    public SliderBuilder()
        : base(new Slider()) { }

    /// <summary>Rotates the anatomy 90°: fill grows upward, hit mapping runs bottom (Min) to top (Max).</summary>
    public SliderBuilder Vertical()
    {
        Control.Orientation = Orientation.Vertical;
        return this;
    }

    /// <summary>Sets the orientation explicitly (default <see cref="Orientation.Horizontal"/>).</summary>
    public SliderBuilder WithOrientation(Orientation orientation)
    {
        Control.Orientation = orientation;
        return this;
    }

    /// <summary>Sets the current value.</summary>
    public SliderBuilder Value(double v)
    {
        Control.Value = v;
        return this;
    }

    /// <summary>Sets the minimum and maximum of the value range.</summary>
    public SliderBuilder Range(double min, double max)
    {
        Control.Min = min;
        Control.Max = max;
        return this;
    }

    /// <summary>Snaps the value to increments of the given step.</summary>
    public SliderBuilder Step(double s)
    {
        Control.Step = s;
        return this;
    }

    /// <summary>Sets the thumb shape.</summary>
    public SliderBuilder ThumbShape(SliderThumbShape shape)
    {
        Control.ThumbShape = shape;
        return this;
    }

    /// <summary>Shows a live value bubble above (or beside, when <see cref="Orientation.Vertical"/>)
    /// the thumb while dragging or while keyboard focus is visible.</summary>
    public SliderBuilder ShowValueTooltip(bool show = true)
    {
        Control.ShowValueTooltip = show;
        return this;
    }

    /// <summary>Sets a custom formatter for the value tooltip bubble text.</summary>
    public SliderBuilder ValueFormat(Func<double, string> format)
    {
        Control.ValueFormat = format;
        return this;
    }

    /// <summary>Two-way double binding for Value.</summary>
    public SliderBuilder Bind<TSource>(TSource source, Expression<Func<TSource, double>> prop)
        where TSource : INotifyPropertyChanged
    {
        Control.Bind(source, prop);
        return this;
    }
}
