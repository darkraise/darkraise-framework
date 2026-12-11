namespace Darkraise.Testing;

/// <summary>Runs code and returns the exception it throws, with xUnit's names; a <see cref="SkipException"/> is not recorded.</summary>
public static class Record
{
    /// <summary>Runs <paramref name="testCode"/> and returns what it throws.</summary>
    /// <param name="testCode">The code to run.</param>
    /// <returns>The exception thrown, or null.</returns>
    public static Exception? Exception(Action testCode)
    {
        ArgumentNullException.ThrowIfNull(testCode);
        try
        {
            testCode();
            return null;
        }
        catch (Exception exception) when (exception is not SkipException)
        {
            return exception;
        }
    }

    /// <summary>Runs <paramref name="testCode"/> and returns what it throws; returning a task is an error.</summary>
    /// <param name="testCode">The code to run; its result is ignored.</param>
    /// <returns>The exception thrown, or null.</returns>
    public static Exception? Exception(Func<object?> testCode)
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
        if (result is Task or ValueTask)
            throw new InvalidOperationException(
                "You must call Assert.ThrowsAsync, Assert.DoesNotThrowAsync, or Record.ExceptionAsync when testing async code."
            );
        return null;
    }

    /// <summary>Awaits the task <paramref name="testCode"/> returns and returns what it throws.</summary>
    /// <param name="testCode">The code to run.</param>
    /// <returns>The exception thrown, or null.</returns>
    public static async ValueTask<Exception?> ExceptionAsync(Func<Task> testCode)
    {
        ArgumentNullException.ThrowIfNull(testCode);
        try
        {
            await testCode().ConfigureAwait(false);
            return null;
        }
        catch (Exception exception) when (exception is not SkipException)
        {
            return exception;
        }
    }
}
