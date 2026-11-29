namespace Darkraise.Data.Testing;

/// <summary>The assertions of the behaviour tests.</summary>
public static class Check
{
    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new BehaviourFailedException($"{what}: expected {expected}, actual {actual}");
    }

    public static void True(bool condition, string what)
    {
        if (!condition)
            throw new BehaviourFailedException(what);
    }

    public static async Task<TException> ThrowsAsync<TException>(Func<Task> action, string what)
        where TException : Exception
    {
        ArgumentNullException.ThrowIfNull(action);
        string thrown = "nothing";
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (TException expected)
        {
            return expected;
        }
        catch (Exception other)
        {
            thrown = other.GetType().Name;
        }
        throw new BehaviourFailedException($"{what}: expected {typeof(TException).Name}, {thrown} was thrown");
    }
}
