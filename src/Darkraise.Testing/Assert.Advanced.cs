using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Darkraise.Testing.Internal;

namespace Darkraise.Testing;

public static partial class Assert
{
    // Prefer set membership over Equal<T>(T, T) for concrete sets. HashSet and SortedSet
    // implement both interfaces. Different priorities keep mixed arguments unambiguous,
    // while collection literals still bind to the existing sequence overloads.
    /// <summary>Compares set membership with the expected set's comparer.</summary>
    [OverloadResolutionPriority(2)]
    public static void Equal<T>(ISet<T>? expected, ISet<T>? actual)
    {
        if (!SameMembers(expected, actual))
            throw ValuesDiffer(expected, actual);
    }

    /// <summary>Fails if the sets have identical membership.</summary>
    [OverloadResolutionPriority(2)]
    public static void NotEqual<T>(ISet<T>? expected, ISet<T>? actual)
    {
        if (SameMembers(expected, actual))
            throw Failure("NotEqual", "Sets have the same members", Pair(expected, actual));
    }

    /// <summary>Compares read-only sets with the expected set's comparer.</summary>
    [OverloadResolutionPriority(1)]
    public static void Equal<T>(IReadOnlySet<T>? expected, IReadOnlySet<T>? actual)
    {
        if (!SameMembers(expected, actual))
            throw ValuesDiffer(expected, actual);
    }

    /// <summary>Fails if the read-only sets have identical membership.</summary>
    [OverloadResolutionPriority(1)]
    public static void NotEqual<T>(IReadOnlySet<T>? expected, IReadOnlySet<T>? actual)
    {
        if (SameMembers(expected, actual))
            throw Failure("NotEqual", "Sets have the same members", Pair(expected, actual));
    }

    private static bool SameMembers<T>(ISet<T>? expected, ISet<T>? actual) =>
        expected is null ? actual is null : actual is not null && expected.Count == actual.Count && expected.SetEquals(actual);

    private static bool SameMembers<T>(IReadOnlySet<T>? expected, IReadOnlySet<T>? actual) =>
        expected is null ? actual is null : actual is not null && expected.Count == actual.Count && expected.SetEquals(actual);

    /// <summary>Checks that the runtime type matches exactly.</summary>
    public static void IsType(Type expectedType, [NotNull] object? value)
    {
        ArgumentNullException.ThrowIfNull(expectedType);
        if (value?.GetType() != expectedType)
            throw TypeFailure("IsType", "Value is not the exact type", expectedType, value?.GetType());
    }

    /// <summary>Rejects instances assignable to T.</summary>
    public static void IsNotAssignableFrom<T>(object? value)
    {
        if (value is T)
            throw TypeFailure("IsNotAssignableFrom", "Value is assignable", typeof(T), value.GetType());
    }

    /// <summary>Rejects the exact type or all types assignable to it.</summary>
    public static void IsNotType<T>(object? value, bool exactMatch)
    {
        if (exactMatch)
            IsNotType<T>(value);
        else if (value is T)
            throw TypeFailure("IsNotType", "Value is assignable", typeof(T), value.GetType());
    }

    /// <summary>Uses the supplied expression's options and timeout.</summary>
    public static void DoesNotMatch(Regex expectedRegex, string? actualString)
    {
        ArgumentNullException.ThrowIfNull(expectedRegex);
        if (actualString is not null && expectedRegex.Match(actualString) is { Success: true } match)
            throw Failure(
                "DoesNotMatch",
                "Match found at index " + Number(match.Index),
                "String: " + ValueFormatter.Format(actualString),
                "RegEx:  " + ValueFormatter.Format(expectedRegex.ToString())
            );
    }

    /// <summary>Checks that all members of actual belong to the expected set.</summary>
    public static void Subset<T>(ISet<T> expectedSubset, ISet<T>? actual)
    {
        ArgumentNullException.ThrowIfNull(expectedSubset);
        if (actual is null || !actual.IsSubsetOf(expectedSubset))
            throw Failure("Subset", "Value is not a subset", Pair(expectedSubset, actual));
    }
}
