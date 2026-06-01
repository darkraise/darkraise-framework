namespace Darkraise.Win32UI.Builder;

using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;

public class SliderBuilder : ViewBuilder<Slider, SliderBuilder>
{
    public SliderBuilder()
        : base(new Slider()) { }

    public SliderBuilder Value(double v)
    {
        Control.Value = v;
        return this;
    }

    public SliderBuilder Range(double min, double max)
    {
        Control.Min = min;
        Control.Max = max;
        return this;
    }

    public SliderBuilder Step(double s)
    {
        Control.Step = s;
        return this;
    }

    public SliderBuilder ThumbShape(SliderThumbShape shape)
    {
        Control.ThumbShape = shape;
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
