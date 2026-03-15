using System.Globalization;
using System.Windows.Data;

namespace Darkraise.WpfEx.Converters;

/// <summary>
/// Base class for boolean to value converters.
/// </summary>
/// <typeparam name="T">The target value type.</typeparam>
public abstract class BooleanConverterBase<T> : IValueConverter
{
    /// <summary>
    /// Creates a new BooleanConverterBase with the specified true and false values.
    /// </summary>
    /// <param name="trueValue">The value to return when the boolean is true.</param>
    /// <param name="falseValue">The value to return when the boolean is false.</param>
    protected BooleanConverterBase(T trueValue, T falseValue)
    {
        TrueValue = trueValue;
        FalseValue = falseValue;
    }

    /// <summary>
    /// Gets or sets the value to return when the boolean is true.
    /// </summary>
    public T TrueValue { get; set; }

    /// <summary>
    /// Gets or sets the value to return when the boolean is false.
    /// </summary>
    public T FalseValue { get; set; }

    /// <inheritdoc />
    public virtual object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool boolValue && boolValue ? TrueValue : FalseValue;

    /// <inheritdoc />
    public virtual object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is T tValue && EqualityComparer<T>.Default.Equals(tValue, TrueValue);
}
