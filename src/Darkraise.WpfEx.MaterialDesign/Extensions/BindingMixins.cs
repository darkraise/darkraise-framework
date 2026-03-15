using System.Windows;
using System.Windows.Data;

namespace Darkraise.WpfEx.Extensions;

/// <summary>
/// Extension methods for WPF bindings.
/// </summary>
public static class BindingMixins
{
    private static readonly DependencyProperty EvalProperty = DependencyProperty.RegisterAttached(
        "Eval",
        typeof(object),
        typeof(BindingMixins),
        new PropertyMetadata(default(object))
    );

    /// <summary>
    /// Evaluates a binding and returns the result.
    /// </summary>
    public static T? Evaluate<T>(this BindingBase binding, DependencyObject target)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(target);

        BindingOperations.SetBinding(target, EvalProperty, binding);
        return target.GetValue(EvalProperty) is T value ? value : default;
    }
}
