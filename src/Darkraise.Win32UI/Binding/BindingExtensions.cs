namespace Darkraise.Win32UI.Binding;

using System.ComponentModel;
using System.Linq.Expressions;
using Darkraise.Win32UI.Controls;

public static class BindingExtensions
{
    private static readonly Dictionary<Control, List<IDisposable>> _bindings = [];
    private static readonly Lock _bindingsGate = new();

    /// <summary>
    /// One-way bind: source property changes invoke the apply action on the control.
    /// </summary>
    public static TControl Bind<TControl, TSource, TProp>(
        this TControl control,
        TSource source,
        Expression<Func<TSource, TProp>> sourceProperty,
        Action<TProp> apply
    )
        where TControl : Control
        where TSource : INotifyPropertyChanged
    {
        var binding = new Binding<TSource, TProp>(source, sourceProperty, apply);
        TrackBinding(control, binding);
        return control;
    }

    /// <summary>
    /// Bind a TextBox.Text to a string property (two-way).
    /// </summary>
    public static TextBox Bind<TSource>(this TextBox textBox, TSource source, Expression<Func<TSource, string>> sourceProperty)
        where TSource : INotifyPropertyChanged
    {
        var binding = new Binding<TSource, string>(
            source,
            sourceProperty,
            value =>
            {
                if (textBox.Text != value)
                    textBox.Text = value;
            },
            value =>
            { /* will be called from UpdateSource */
            },
            BindingMode.TwoWay
        );

        textBox.TextChanged += newText => binding.UpdateSource(newText);
        TrackBinding(textBox, binding);
        return textBox;
    }

    /// <summary>
    /// Bind a Label.Text to a string property (one-way).
    /// </summary>
    public static Label BindText<TSource>(this Label label, TSource source, Expression<Func<TSource, string>> sourceProperty)
        where TSource : INotifyPropertyChanged
    {
        return label.Bind(source, sourceProperty, value => label.Text = value);
    }

    /// <summary>
    /// Bind a CheckBox.IsChecked to a bool property (two-way).
    /// </summary>
    public static CheckBox Bind<TSource>(this CheckBox checkBox, TSource source, Expression<Func<TSource, bool>> sourceProperty)
        where TSource : INotifyPropertyChanged
    {
        var binding = new Binding<TSource, bool>(
            source,
            sourceProperty,
            value => checkBox.IsChecked = value,
            null,
            BindingMode.TwoWay
        );

        checkBox.CheckedChanged += value => binding.UpdateSource(value);
        TrackBinding(checkBox, binding);
        return checkBox;
    }

    /// <summary>
    /// Bind a Slider.Value to a double property (two-way).
    /// </summary>
    public static Slider Bind<TSource>(this Slider slider, TSource source, Expression<Func<TSource, double>> sourceProperty)
        where TSource : INotifyPropertyChanged
    {
        var binding = new Binding<TSource, double>(
            source,
            sourceProperty,
            value => slider.Value = value,
            null,
            BindingMode.TwoWay
        );

        slider.ValueChanged += value => binding.UpdateSource(value);
        TrackBinding(slider, binding);
        return slider;
    }

    /// <summary>
    /// Bind a RangeSlider's two ends to two double properties (two-way).
    /// </summary>
    public static RangeSlider Bind<TSource>(
        this RangeSlider slider,
        TSource source,
        Expression<Func<TSource, double>> lowProperty,
        Expression<Func<TSource, double>> highProperty
    )
        where TSource : INotifyPropertyChanged
    {
        var low = new Binding<TSource, double>(source, lowProperty, value => slider.Low = value, null, BindingMode.TwoWay);
        var high = new Binding<TSource, double>(source, highProperty, value => slider.High = value, null, BindingMode.TwoWay);
        slider.ValueChanged += () =>
        {
            low.UpdateSource(slider.Low);
            high.UpdateSource(slider.High);
        };
        TrackBinding(slider, low);
        TrackBinding(slider, high);
        return slider;
    }

    /// <summary>
    /// Bind an AngleSlider.ValueDegrees to a float property (two-way).
    /// </summary>
    public static AngleSlider Bind<TSource>(
        this AngleSlider slider,
        TSource source,
        Expression<Func<TSource, float>> sourceProperty
    )
        where TSource : INotifyPropertyChanged
    {
        var binding = new Binding<TSource, float>(
            source,
            sourceProperty,
            value => slider.ValueDegrees = value,
            null,
            BindingMode.TwoWay
        );

        slider.ValueChanged += value => binding.UpdateSource(value);
        TrackBinding(slider, binding);
        return slider;
    }

    /// <summary>
    /// Bind visibility to a bool property (one-way).
    /// </summary>
    public static TControl BindVisibility<TControl, TSource>(
        this TControl control,
        TSource source,
        Expression<Func<TSource, bool>> sourceProperty
    )
        where TControl : Control
        where TSource : INotifyPropertyChanged
    {
        return control.Bind(source, sourceProperty, value => control.Visible = value);
    }

    /// <summary>
    /// Dispose all bindings for a control (called on control disposal).
    /// </summary>
    internal static int TrackedControlCountForTest
    {
        get
        {
            lock (_bindingsGate)
                return _bindings.Count;
        }
    }

    internal static int TrackedBindingCountForTest(Control control)
    {
        lock (_bindingsGate)
            return _bindings.TryGetValue(control, out var list) ? list.Count : 0;
    }

    public static void DisposeBindings(Control control)
    {
        List<IDisposable>? list;
        lock (_bindingsGate)
            _bindings.Remove(control, out list);
        if (list is null)
            return;
        // The removed list is private to this call, so a binding's Dispose may re-enter the registry.
        foreach (var binding in list)
            binding.Dispose();
    }

    /// <summary>Ties an externally created binding's lifetime to a control (disposed with the tree).</summary>
    internal static void Track(Control control, IDisposable binding) => TrackBinding(control, binding);

    private static void TrackBinding(Control control, IDisposable binding)
    {
        lock (_bindingsGate)
        {
            if (!_bindings.TryGetValue(control, out var list))
            {
                list = [];
                _bindings[control] = list;
            }
            list.Add(binding);
        }
    }
}
