// The cases block on the tasks the asynchronous assertions return (a case is a synchronous action), and one row is the
// non-generic Throws over a Type.
#pragma warning disable xUnit1031, xUnit2015, CA2263
using D = Darkraise.Testing.Assert;
using X = Xunit.Assert;

namespace Darkraise.Tests.Testing.Assertions;

internal static partial class DifferentialCases
{
    // What each body throws, and whether an exact and a compatible check of ArgumentException pass on it.
    private static readonly (string Name, Func<Exception?> Make, bool Exact, bool Compatible)[] Thrown =
    [
        ("throws exactly the type", () => new ArgumentException("a"), true, true),
        ("throws a derived type", () => new ArgumentNullException("p"), false, true),
        ("throws an unrelated type", () => new InvalidOperationException("x"), false, false),
        ("throws nothing", () => null, false, false),
    ];

    public static IReadOnlyList<DifferentialCase> Exceptions =>
        field ??= [.. ThrowingActions(), .. ThrowingFunctions(), .. ThrowingTasks()];

    private static void Raise(Exception? exception)
    {
        if (exception is not null)
            throw exception;
    }

    private static int Produce(Exception? exception)
    {
        Raise(exception);
        return 1;
    }

    private static async Task RaiseBeforeAwait(Exception? exception)
    {
        Raise(exception);
        await Task.Yield();
    }

    private static async Task RaiseAfterAwait(Exception? exception)
    {
        await Task.Yield();
        Raise(exception);
    }

    private static IEnumerable<DifferentialCase> ThrowingActions()
    {
        const string throws = "Assert.Throws<T>(System.Action)";
        const string throwsAny = "Assert.ThrowsAny<T>(System.Action)";
        foreach ((string name, Func<Exception?> make, bool exact, bool compatible) in Thrown)
        {
            yield return Case(
                throws,
                name,
                exact,
                () => X.Throws<ArgumentException>(() => Raise(make())),
                () => D.Throws<ArgumentException>(() => Raise(make()))
            );
            yield return Case(
                throwsAny,
                name,
                compatible,
                () => X.ThrowsAny<ArgumentException>(() => Raise(make())),
                () => D.ThrowsAny<ArgumentException>(() => Raise(make()))
            );
        }
    }

    private static IEnumerable<DifferentialCase> ThrowingFunctions()
    {
        const string throws = "Assert.Throws<T>(System.Func<object>)";
        const string throwsType = "Assert.Throws(System.Type, System.Func<object>)";
        const string throwsAny = "Assert.ThrowsAny<T>(System.Func<object>)";
        foreach ((string name, Func<Exception?> make, bool exact, bool compatible) in Thrown)
        {
            yield return Case(
                throws,
                name,
                exact,
                () => X.Throws<ArgumentException>(() => Produce(make())),
                () => D.Throws<ArgumentException>(() => Produce(make()))
            );
            yield return Case(
                throwsType,
                name,
                exact,
                () => X.Throws(typeof(ArgumentException), () => Produce(make())),
                () => D.Throws(typeof(ArgumentException), () => Produce(make()))
            );
            yield return Case(
                throwsAny,
                name,
                compatible,
                () => X.ThrowsAny<ArgumentException>(() => Produce(make())),
                () => D.ThrowsAny<ArgumentException>(() => Produce(make()))
            );
        }

        yield return Case(
            throws,
            "returns a task",
            false,
            () => X.Throws<ArgumentException>(() => (object)Task.CompletedTask),
            () => D.Throws<ArgumentException>(() => (object)Task.CompletedTask)
        );
        yield return Case(
            throwsAny,
            "returns a task",
            false,
            () => X.ThrowsAny<ArgumentException>(() => (object)Task.CompletedTask),
            () => D.ThrowsAny<ArgumentException>(() => (object)Task.CompletedTask)
        );
    }

    private static IEnumerable<DifferentialCase> ThrowingTasks()
    {
        const string throwsAsync = "Assert.ThrowsAsync<T>(System.Func<System.Threading.Tasks.Task>)";
        const string throwsAnyAsync = "Assert.ThrowsAnyAsync<T>(System.Func<System.Threading.Tasks.Task>)";
        foreach ((string name, Func<Exception?> make, bool exact, bool compatible) in Thrown)
        {
            yield return Case(
                throwsAsync,
                name + " before its first await",
                exact,
                () => X.ThrowsAsync<ArgumentException>(() => RaiseBeforeAwait(make())).GetAwaiter().GetResult(),
                () => D.ThrowsAsync<ArgumentException>(() => RaiseBeforeAwait(make())).GetAwaiter().GetResult()
            );
            yield return Case(
                throwsAsync,
                name + " after its first await",
                exact,
                () => X.ThrowsAsync<ArgumentException>(() => RaiseAfterAwait(make())).GetAwaiter().GetResult(),
                () => D.ThrowsAsync<ArgumentException>(() => RaiseAfterAwait(make())).GetAwaiter().GetResult()
            );
            yield return Case(
                throwsAnyAsync,
                name + " before its first await",
                compatible,
                () => X.ThrowsAnyAsync<ArgumentException>(() => RaiseBeforeAwait(make())).GetAwaiter().GetResult(),
                () => D.ThrowsAnyAsync<ArgumentException>(() => RaiseBeforeAwait(make())).GetAwaiter().GetResult()
            );
            yield return Case(
                throwsAnyAsync,
                name + " after its first await",
                compatible,
                () => X.ThrowsAnyAsync<ArgumentException>(() => RaiseAfterAwait(make())).GetAwaiter().GetResult(),
                () => D.ThrowsAnyAsync<ArgumentException>(() => RaiseAfterAwait(make())).GetAwaiter().GetResult()
            );
        }
    }
}
