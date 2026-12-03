namespace Darkraise.Testing;

public static partial class Assert
{
    /// <summary>Passes when <paramref name="testCode"/> throws exactly <typeparamref name="T"/>, and returns the exception.</summary>
    /// <typeparam name="T">The exception type expected.</typeparam>
    /// <param name="testCode">The code to run.</param>
    /// <returns>The exception thrown.</returns>
    public static T Throws<T>(Action testCode)
        where T : Exception => (T)Exact(typeof(T), Record.Exception(testCode));

    /// <summary>Passes when <paramref name="testCode"/> throws exactly <typeparamref name="T"/>, and returns the exception.</summary>
    /// <typeparam name="T">The exception type expected.</typeparam>
    /// <param name="testCode">The code to run; its result is ignored, and returning a task is an error.</param>
    /// <returns>The exception thrown.</returns>
    public static T Throws<T>(Func<object?> testCode)
        where T : Exception => (T)Exact(typeof(T), Capture(testCode, "ThrowsAsync"));

    /// <summary>Passes when <paramref name="testCode"/> throws exactly <paramref name="exceptionType"/>, and returns the exception.</summary>
    /// <param name="exceptionType">The exception type expected.</param>
    /// <param name="testCode">The code to run; its result is ignored, and returning a task is an error.</param>
    /// <returns>The exception thrown.</returns>
    public static Exception Throws(Type exceptionType, Func<object?> testCode)
    {
        ArgumentNullException.ThrowIfNull(exceptionType);
        return Exact(exceptionType, Capture(testCode, "ThrowsAsync"));
    }

    /// <summary>Passes when <paramref name="testCode"/> throws <typeparamref name="T"/> or a type derived from it, and returns the exception.</summary>
    /// <typeparam name="T">The exception type expected.</typeparam>
    /// <param name="testCode">The code to run.</param>
    /// <returns>The exception thrown.</returns>
    public static T ThrowsAny<T>(Action testCode)
        where T : Exception => Compatible<T>(Record.Exception(testCode));

    /// <summary>Passes when <paramref name="testCode"/> throws <typeparamref name="T"/> or a type derived from it, and returns the exception.</summary>
    /// <typeparam name="T">The exception type expected.</typeparam>
    /// <param name="testCode">The code to run; its result is ignored, and returning a task is an error.</param>
    /// <returns>The exception thrown.</returns>
    public static T ThrowsAny<T>(Func<object?> testCode)
        where T : Exception => Compatible<T>(Capture(testCode, "ThrowsAnyAsync"));

    /// <summary>Passes when the task <paramref name="testCode"/> returns throws exactly <typeparamref name="T"/>, and returns the exception.</summary>
    /// <typeparam name="T">The exception type expected.</typeparam>
    /// <param name="testCode">The code to run.</param>
    /// <returns>The exception thrown.</returns>
    public static async Task<T> ThrowsAsync<T>(Func<Task> testCode)
        where T : Exception => (T)Exact(typeof(T), await Record.ExceptionAsync(testCode).ConfigureAwait(false));

    /// <summary>
    /// Passes when the task <paramref name="testCode"/> returns throws <typeparamref name="T"/> or a type derived from it,
    /// and returns the exception.
    /// </summary>
    /// <typeparam name="T">The exception type expected.</typeparam>
    /// <param name="testCode">The code to run.</param>
    /// <returns>The exception thrown.</returns>
    public static async Task<T> ThrowsAnyAsync<T>(Func<Task> testCode)
        where T : Exception => Compatible<T>(await Record.ExceptionAsync(testCode).ConfigureAwait(false));

    // xUnit's Assert.Throws over a Func<object?> rejects a returned task (not a ValueTask, which Record.Exception also rejects).
    private static Exception? Capture(Func<object?> testCode, string asyncName)
    {
        ArgumentNullException.ThrowIfNull(testCode);
        object? result;
        try
        {
            result = testCode();
        }
        catch (Exception exception) when (exception is not SkipException)
        {
            return exception;
        }
        if (result is Task)
            throw new InvalidOperationException($"You must call Assert.{asyncName} when testing async code");
        return null;
    }

    private static Exception Exact(Type expected, Exception? exception)
    {
        if (exception is null)
            throw Failure("Throws", "No exception was thrown", "Expected: " + TypeName(expected));
        if (exception.GetType() != expected)
            throw Failure(
                "Throws",
                "Exception type was not an exact match",
                "Expected: " + TypeName(expected),
                "Actual:   " + TypeName(exception.GetType())
            );
        return exception;
    }

    private static T Compatible<T>(Exception? exception)
        where T : Exception
    {
        if (exception is null)
            throw Failure("ThrowsAny", "No exception was thrown", "Expected: " + TypeName(typeof(T)));
        if (exception is not T typed)
            throw Failure(
                "ThrowsAny",
                "Exception type was not compatible",
                "Expected: " + TypeName(typeof(T)),
                "Actual:   " + TypeName(exception.GetType())
            );
        return typed;
    }
}
