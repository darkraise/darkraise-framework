using System.Diagnostics.CodeAnalysis;
using Darkraise.Testing.Internal;

namespace Darkraise.Testing;

/// <summary>Assertions with xUnit's names and outcomes, written without reflection.</summary>
public static partial class Assert
{
    /// <summary>Passes when <paramref name="condition"/> is true.</summary>
    /// <param name="condition">The value to test.</param>
    public static void True([DoesNotReturnIf(false)] bool condition) => True((bool?)condition, null);

    /// <summary>Passes when <paramref name="condition"/> is true.</summary>
    /// <param name="condition">The value to test.</param>
    public static void True([DoesNotReturnIf(false)] bool? condition) => True(condition, null);

    /// <summary>Passes when <paramref name="condition"/> is true.</summary>
    /// <param name="condition">The value to test.</param>
    /// <param name="userMessage">The message to fail with.</param>
    public static void True([DoesNotReturnIf(false)] bool condition, string? userMessage) => True((bool?)condition, userMessage);

    /// <summary>Passes when <paramref name="condition"/> is true.</summary>
    /// <param name="condition">The value to test.</param>
    /// <param name="userMessage">The message to fail with.</param>
    public static void True([DoesNotReturnIf(false)] bool? condition, string? userMessage)
    {
        if (condition is not true)
            throw Failure("True", userMessage ?? (condition is null ? "Value is null" : "Value is false"));
    }

    /// <summary>Passes when <paramref name="condition"/> is false.</summary>
    /// <param name="condition">The value to test.</param>
    public static void False([DoesNotReturnIf(true)] bool condition) => False((bool?)condition, null);

    /// <summary>Passes when <paramref name="condition"/> is false.</summary>
    /// <param name="condition">The value to test.</param>
    public static void False([DoesNotReturnIf(true)] bool? condition) => False(condition, null);

    /// <summary>Passes when <paramref name="condition"/> is false.</summary>
    /// <param name="condition">The value to test.</param>
    /// <param name="userMessage">The message to fail with.</param>
    public static void False([DoesNotReturnIf(true)] bool condition, string? userMessage) => False((bool?)condition, userMessage);

    /// <summary>Passes when <paramref name="condition"/> is false.</summary>
    /// <param name="condition">The value to test.</param>
    /// <param name="userMessage">The message to fail with.</param>
    public static void False([DoesNotReturnIf(true)] bool? condition, string? userMessage)
    {
        if (condition is not false)
            throw Failure("False", userMessage ?? (condition is null ? "Value is null" : "Value is true"));
    }

    /// <summary>Passes when <paramref name="value"/> is null.</summary>
    /// <param name="value">The value to test.</param>
    public static void Null([MaybeNull] object? value)
    {
        if (value is not null)
            throw Failure("Null", "Value is not null", "Actual:   " + ValueFormatter.Format(value));
    }

    /// <summary>Passes when <paramref name="value"/> has no value.</summary>
    /// <typeparam name="T">The underlying value type.</typeparam>
    /// <param name="value">The value to test.</param>
    public static void Null<T>(T? value)
        where T : struct
    {
        if (value.HasValue)
            throw Failure("Null", "Value is not null", "Actual:   " + ValueFormatter.Format(value.Value));
    }

    /// <summary>Passes when <paramref name="value"/> is not null.</summary>
    /// <param name="value">The value to test.</param>
    public static void NotNull([NotNull] object? value)
    {
        if (value is null)
            throw Failure("NotNull", "Value is null");
    }

    /// <summary>Passes when <paramref name="value"/> has a value, and returns it.</summary>
    /// <typeparam name="T">The underlying value type.</typeparam>
    /// <param name="value">The value to test.</param>
    /// <returns>The value.</returns>
    public static T NotNull<T>([NotNull] T? value)
        where T : struct => value ?? throw Failure("NotNull", "Value is null");

    /// <summary>Passes when both arguments are the same instance.</summary>
    /// <param name="expected">The expected instance.</param>
    /// <param name="actual">The actual instance.</param>
    public static void Same(object? expected, object? actual)
    {
        if (!ReferenceEquals(expected, actual))
            throw Failure("Same", "Values are not the same instance", Pair(expected, actual));
    }

    /// <summary>Passes when the arguments are different instances.</summary>
    /// <param name="expected">The instance not expected.</param>
    /// <param name="actual">The actual instance.</param>
    public static void NotSame(object? expected, object? actual)
    {
        if (ReferenceEquals(expected, actual))
            throw Failure("NotSame", "Values are the same instance");
    }

    /// <summary>Fails the test.</summary>
    /// <param name="message">Why the test failed.</param>
    [DoesNotReturn]
    public static void Fail(string? message = null) => throw Failure("Fail", message ?? "Call to Assert.Fail");

    /// <summary>Skips the test.</summary>
    /// <param name="reason">Why the test is skipped.</param>
    [DoesNotReturn]
    public static void Skip(string reason) => throw new SkipException(reason);

    /// <summary>Skips the test when <paramref name="condition"/> is true.</summary>
    /// <param name="condition">Whether to skip.</param>
    /// <param name="reason">Why the test is skipped.</param>
    public static void SkipWhen([DoesNotReturnIf(true)] bool condition, string reason)
    {
        if (condition)
            throw new SkipException(reason);
    }

    /// <summary>Skips the test unless <paramref name="condition"/> is true.</summary>
    /// <param name="condition">Whether to run.</param>
    /// <param name="reason">Why the test is skipped.</param>
    public static void SkipUnless([DoesNotReturnIf(false)] bool condition, string reason)
    {
        if (!condition)
            throw new SkipException(reason);
    }

    private static AssertionFailedException Failure(string name, string reason, params string[] lines) =>
        new(
            lines.Length == 0
                ? $"Assert.{name}() Failure: {reason}"
                : $"Assert.{name}() Failure: {reason}\n" + string.Join('\n', lines)
        );

    private static string Pair(object? expected, object? actual) =>
        "Expected: " + ValueFormatter.Format(expected) + "\nActual:   " + ValueFormatter.Format(actual);
}
