using System.Runtime.ExceptionServices;

namespace Darkraise.Testing;

public static partial class Assert
{
    /// <summary>Executes each check in order and reports failures together.</summary>
    public static void Multiple(params Action[] checks)
    {
        ArgumentNullException.ThrowIfNull(checks);
        List<(int, Exception)>? failures = null;
        for (int i = 0; i < checks.Length; i++)
        {
            try
            {
                checks[i]();
            }
            catch (Exception error) when (CanCollect(error, failures is not null))
            {
                (failures ??= []).Add((i, error));
            }
        }
        if (failures is not null)
            ReportMultiple("Multiple", failures);
    }

    /// <summary>Awaits each check in order and reports failures together.</summary>
    public static async Task MultipleAsync(params Func<Task>[] checks)
    {
        ArgumentNullException.ThrowIfNull(checks);
        List<(int, Exception)>? failures = null;
        for (int i = 0; i < checks.Length; i++)
        {
            try
            {
                await checks[i]().ConfigureAwait(false);
            }
            catch (Exception error) when (CanCollect(error, failures is not null))
            {
                (failures ??= []).Add((i, error));
            }
        }
        if (failures is not null)
            ReportMultiple("MultipleAsync", failures);
    }

    private static void ReportMultiple(string name, List<(int Index, Exception Error)> failures)
    {
        if (failures.Count == 1)
            ExceptionDispatchInfo.Throw(failures[0].Error);
        throw Failure(name, "One or more checks failed", [.. failures.Select(f => DescribeFailure(f.Index, f.Error))]);
    }

    /// <summary>Awaits one check per item and collects failures in enumeration order.</summary>
    public static Task AllAsync<T>(IEnumerable<T> collection, Func<T, Task> action, bool throwIfEmpty = false)
    {
        ArgumentNullException.ThrowIfNull(action);
        return AllAsync(collection, (item, _) => action(item), throwIfEmpty);
    }

    /// <summary>Awaits each indexed check, optionally requiring at least one item.</summary>
    public static async Task AllAsync<T>(IEnumerable<T> collection, Func<T, int, Task> action, bool throwIfEmpty = false)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(action);
        List<string>? failures = null;
        int index = 0;
        foreach (T item in collection)
        {
            try
            {
                await action(item, index).ConfigureAwait(false);
            }
            catch (Exception error) when (CanCollect(error, failures is not null))
            {
                (failures ??= []).Add(DescribeFailure(index, error));
            }
            index++;
        }
        if (throwIfEmpty && index == 0)
            throw Failure("AllAsync", "Collection was empty");
        if (failures is not null)
            throw Failure("AllAsync", "One or more checks failed", [.. failures]);
    }

    /// <summary>Checks an async stream without buffering it.</summary>
    public static Task AllAsync<T>(IAsyncEnumerable<T> collection, Func<T, Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return AllAsync(collection, (item, _) => action(item));
    }

    /// <summary>Awaits each indexed check as the stream yields items.</summary>
    public static async Task AllAsync<T>(IAsyncEnumerable<T> collection, Func<T, int, Task> action)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(action);
        List<string>? failures = null;
        int index = 0;
        await foreach (T item in collection.WithCancellation(TestContext.Current.CancellationToken).ConfigureAwait(false))
        {
            try
            {
                await action(item, index).ConfigureAwait(false);
            }
            catch (Exception error) when (CanCollect(error, failures is not null))
            {
                (failures ??= []).Add(DescribeFailure(index, error));
            }
            index++;
        }
        if (failures is not null)
            throw Failure("AllAsync", "One or more checks failed", [.. failures]);
    }

    // An initial skip belongs to the runner. A later skip must not hide an earlier failure.
    private static bool CanCollect(Exception error, bool alreadyFailed) =>
        error is not OperationCanceledException && (error is not SkipException || alreadyFailed);

    private static string DescribeFailure(int index, Exception error) =>
        "[" + Number(index) + "] " + error.GetType().Name + ": " + error.Message;

    /// <summary>Awaits exactly one inspector per item, stopping at the first mismatch.</summary>
    public static async Task CollectionAsync<T>(IEnumerable<T> collection, params Func<T, Task>[] elementInspectors)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(elementInspectors);
        int index = 0;
        foreach (T item in collection)
            await InspectItemAsync(item, index++, elementInspectors).ConfigureAwait(false);
        CheckCount(index, elementInspectors.Length);
    }

    /// <summary>Checks one streamed item per inspector in order, stopping at the first mismatch.</summary>
    public static async Task CollectionAsync<T>(IAsyncEnumerable<T> collection, params Func<T, Task>[] elementInspectors)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(elementInspectors);
        int index = 0;
        await foreach (T item in collection.WithCancellation(TestContext.Current.CancellationToken).ConfigureAwait(false))
            await InspectItemAsync(item, index++, elementInspectors).ConfigureAwait(false);
        CheckCount(index, elementInspectors.Length);
    }

    private static async ValueTask InspectItemAsync<T>(T item, int index, Func<T, Task>[] inspectors)
    {
        if (index == inspectors.Length)
            throw Failure("CollectionAsync", "Unexpected item at index " + Number(index));
        try
        {
            await inspectors[index](item).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not (SkipException or OperationCanceledException))
        {
            throw Failure("CollectionAsync", "Item comparison failed", DescribeFailure(index, error));
        }
    }

    private static void CheckCount(int actual, int expected)
    {
        if (actual != expected)
            throw Failure("CollectionAsync", "Expected " + Number(expected) + " items, found " + Number(actual));
    }
}
