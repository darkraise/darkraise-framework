using Darkraise.Testing.Internal;

namespace Darkraise.Testing.Running;

/// <summary>Builds the display names of theory rows.</summary>
public static class TestCaseNames
{
    /// <summary>Appends a row's arguments to a test's name, as <c>name(a, b)</c>.</summary>
    /// <param name="name">The test's display name.</param>
    /// <param name="arguments">The row's arguments. Sequences are labelled without enumerating them.</param>
    /// <returns>The row's display name.</returns>
    public static string WithArguments(string name, object?[] arguments)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(arguments);
        return name + "(" + string.Join(", ", arguments.Select(Argument)) + ")";
    }

    private static string Argument(object? value) =>
        value is System.Collections.IEnumerable and not string ? "<sequence>" : ValueFormatter.Format(value);
}
