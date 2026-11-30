using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Testing;

public static partial class Assert
{
    /// <summary>Passes when <paramref name="value"/> is exactly of type <typeparamref name="T"/>, and returns it as one.</summary>
    /// <typeparam name="T">The type expected.</typeparam>
    /// <param name="value">The value to test.</param>
    /// <returns>The value, cast.</returns>
    public static T IsType<T>([NotNull] object? value) => IsType<T>(value, true);

    /// <summary>
    /// Passes when <paramref name="value"/> is exactly of type <typeparamref name="T"/>, or when <paramref name="exactMatch"/>
    /// is false of a type assignable to it, and returns it as one.
    /// </summary>
    /// <typeparam name="T">The type expected.</typeparam>
    /// <param name="value">The value to test.</param>
    /// <param name="exactMatch">Whether a derived type fails.</param>
    /// <returns>The value, cast.</returns>
    public static T IsType<T>([NotNull] object? value, bool exactMatch)
    {
        if (value is null)
            throw TypeFailure("IsType", "Value is null", typeof(T), null);
        if (exactMatch ? value.GetType() != typeof(T) : value is not T)
            throw TypeFailure(
                "IsType",
                exactMatch ? "Value is not the exact type" : "Value is an incompatible type",
                typeof(T),
                value.GetType()
            );
        return (T)value;
    }

    /// <summary>Passes unless <paramref name="value"/> is exactly of type <typeparamref name="T"/>.</summary>
    /// <typeparam name="T">The type not expected.</typeparam>
    /// <param name="value">The value to test.</param>
    public static void IsNotType<T>(object? value)
    {
        if (value is not null && value.GetType() == typeof(T))
            throw TypeFailure("IsNotType", "Value is the exact type", typeof(T), value.GetType());
    }

    /// <summary>Passes when <paramref name="value"/> is of type <typeparamref name="T"/> or derives from it, and returns it as one.</summary>
    /// <typeparam name="T">The type expected.</typeparam>
    /// <param name="value">The value to test.</param>
    /// <returns>The value, cast.</returns>
    public static T IsAssignableFrom<T>(object? value)
    {
        if (value is T typed)
            return typed;
        throw TypeFailure(
            "IsAssignableFrom",
            value is null ? "Value is null" : "Value is an incompatible type",
            typeof(T),
            value?.GetType()
        );
    }

    private static AssertionFailedException TypeFailure(string name, string reason, Type expected, Type? actual) =>
        Failure(name, reason, "Expected: " + TypeName(expected), "Actual:   " + (actual is null ? "null" : TypeName(actual)));

    private static string TypeName(Type type) => type.FullName ?? type.Name;
}
