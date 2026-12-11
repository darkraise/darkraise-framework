using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Testing.Internal;

namespace Darkraise.Testing;

public static partial class Assert
{
    /// <summary>Passes when <paramref name="action"/> returns for every item of the collection.</summary>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="collection">The collection to inspect.</param>
    /// <param name="action">The check each item must pass; it fails by throwing.</param>
    public static void All<T>(IEnumerable<T> collection, Action<T> action)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(action);

        List<string> failures = [];
        int index = 0;
        foreach (T item in collection)
        {
            try
            {
                action(item);
            }
            catch (Exception exception)
            {
                failures.Add("[" + Number(index) + "]: Item: " + ValueFormatter.Format(item));
                failures.Add("     Error: " + Indent(exception.Message, "            "));
            }
            index++;
        }

        if (failures.Count > 0)
            throw Failure(
                "All",
                Number(failures.Count / 2) + " out of " + Number(index) + " items in the collection did not pass",
                [.. failures]
            );
    }

    /// <summary>Passes when the collection has one item per inspector and each inspector returns for its item.</summary>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="collection">The collection to inspect.</param>
    /// <param name="elementInspectors">One check per item, in order; each fails by throwing.</param>
    public static void Collection<T>(IEnumerable<T> collection, params Action<T>[] elementInspectors)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(elementInspectors);

        List<T> items = [.. collection];
        for (int index = 0; index < items.Count && index < elementInspectors.Length; index++)
        {
            try
            {
                elementInspectors[index](items[index]);
            }
            catch (Exception exception)
            {
                throw Failure(
                    "Collection",
                    "Item comparison failure at index " + Number(index),
                    "Collection: " + ValueFormatter.Format(items),
                    "Error:      " + Indent(exception.Message, "            ")
                );
            }
        }

        if (items.Count != elementInspectors.Length)
            throw Failure(
                "Collection",
                "Mismatched item count",
                "Expected count: " + Number(elementInspectors.Length),
                "Actual count:   " + Number(items.Count)
            );
    }

    /// <summary>Passes when the collection holds an item equal to <paramref name="expected"/>; a set answers with its own comparer.</summary>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="expected">The item to find.</param>
    /// <param name="collection">The collection to search.</param>
    public static void Contains<T>(T expected, IEnumerable<T> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        if (IndexOf(expected, collection) < 0)
            throw NotFound("Item not found in collection", expected, collection);
    }

    /// <summary>Passes when an item of the collection matches <paramref name="filter"/>.</summary>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="collection">The collection to search.</param>
    /// <param name="filter">The condition an item must meet.</param>
    public static void Contains<T>(IEnumerable<T> collection, Predicate<T> filter)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(filter);
        if (IndexOf(collection, filter) < 0)
            throw Failure("Contains", "Filter not matched in collection", "Collection: " + ValueFormatter.Format(collection));
    }

    /// <summary>Passes when the set contains <paramref name="expected"/> under its own comparer.</summary>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="expected">The item to find.</param>
    /// <param name="set">The set to search.</param>
    public static void Contains<T>(T expected, HashSet<T> set)
    {
        ArgumentNullException.ThrowIfNull(set);
        if (!set.Contains(expected))
            throw NotFound("Item not found in set", expected, set);
    }

    /// <summary>Passes when the set contains <paramref name="expected"/> under its own comparer.</summary>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="expected">The item to find.</param>
    /// <param name="set">The set to search.</param>
    public static void Contains<T>(T expected, SortedSet<T> set)
    {
        ArgumentNullException.ThrowIfNull(set);
        if (!set.Contains(expected))
            throw NotFound("Item not found in set", expected, set);
    }

    /// <summary>Passes when the set contains <paramref name="expected"/> under its own comparer.</summary>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="expected">The item to find.</param>
    /// <param name="set">The set to search.</param>
    public static void Contains<T>(T expected, IReadOnlySet<T> set)
    {
        ArgumentNullException.ThrowIfNull(set);
        if (!set.Contains(expected))
            throw NotFound("Item not found in set", expected, set);
    }

    /// <summary>Passes when no item of the collection equals <paramref name="expected"/>; a set answers with its own comparer.</summary>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="expected">The item that must be absent.</param>
    /// <param name="collection">The collection to search.</param>
    public static void DoesNotContain<T>(T expected, IEnumerable<T> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        int index = IndexOf(expected, collection);
        if (index >= 0)
            throw Found("Item found in collection", index, expected, collection);
    }

    /// <summary>Passes when no item of the collection matches <paramref name="filter"/>.</summary>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="collection">The collection to search.</param>
    /// <param name="filter">The condition no item may meet.</param>
    public static void DoesNotContain<T>(IEnumerable<T> collection, Predicate<T> filter)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(filter);
        int index = IndexOf(collection, filter);
        if (index >= 0)
            throw Failure(
                "DoesNotContain",
                "Filter matched in collection at index " + Number(index),
                "Collection: " + ValueFormatter.Format(collection)
            );
    }

    /// <summary>Passes when the set does not contain <paramref name="expected"/> under its own comparer.</summary>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="expected">The item that must be absent.</param>
    /// <param name="set">The set to search.</param>
    public static void DoesNotContain<T>(T expected, HashSet<T> set)
    {
        ArgumentNullException.ThrowIfNull(set);
        if (set.Contains(expected))
            throw Found("Item found in set", null, expected, set);
    }

    /// <summary>Passes when the set does not contain <paramref name="expected"/> under its own comparer.</summary>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="expected">The item that must be absent.</param>
    /// <param name="set">The set to search.</param>
    public static void DoesNotContain<T>(T expected, IReadOnlySet<T> set)
    {
        ArgumentNullException.ThrowIfNull(set);
        if (set.Contains(expected))
            throw Found("Item found in set", null, expected, set);
    }

    /// <summary>Passes when the collection has no item.</summary>
    /// <param name="collection">The collection to inspect.</param>
    public static void Empty(IEnumerable collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        if (HasItem(collection))
            throw Failure("Empty", "Collection was not empty", "Collection: " + ValueFormatter.Format(collection));
    }

    /// <summary>Passes when the string has no character.</summary>
    /// <param name="value">The string to inspect.</param>
    public static void Empty(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length != 0)
            throw Failure("Empty", "String was not empty", "String: " + ValueFormatter.Format(value));
    }

    /// <summary>Passes when the collection has an item.</summary>
    /// <param name="collection">The collection to inspect.</param>
    public static void NotEmpty(IEnumerable collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        if (!HasItem(collection))
            throw Failure("NotEmpty", "Collection was empty");
    }

    /// <summary>Passes when the collection has exactly one item, and returns it.</summary>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="collection">The collection to inspect.</param>
    /// <returns>The one item.</returns>
    [SuppressMessage(
        "Naming",
        "CA1720:Identifiers should not contain type names",
        Justification = "xUnit's name, which callers bind."
    )]
    public static T Single<T>(IEnumerable<T> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        return SingleOf(collection, null);
    }

    /// <summary>Passes when exactly one item of the collection matches <paramref name="predicate"/>, and returns it.</summary>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="collection">The collection to inspect.</param>
    /// <param name="predicate">The condition the item must meet.</param>
    /// <returns>The one matching item.</returns>
    [SuppressMessage(
        "Naming",
        "CA1720:Identifiers should not contain type names",
        Justification = "xUnit's name, which callers bind."
    )]
    public static T Single<T>(IEnumerable<T> collection, Predicate<T> predicate)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(predicate);
        return SingleOf(collection, predicate);
    }

    /// <summary>Passes when <paramref name="actual"/> holds every item of <paramref name="expectedSuperset"/>.</summary>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="expectedSuperset">The items <paramref name="actual"/> must hold.</param>
    /// <param name="actual">The set to inspect.</param>
    public static void Superset<T>(ISet<T> expectedSuperset, ISet<T>? actual)
    {
        ArgumentNullException.ThrowIfNull(expectedSuperset);
        if (actual is null || !actual.IsSupersetOf(expectedSuperset))
            throw Failure(
                "Superset",
                "Value is not a superset",
                "Expected: " + ValueFormatter.Format(expectedSuperset),
                "Actual:   " + ValueFormatter.Format(actual)
            );
    }

    private static int IndexOf<T>(T expected, IEnumerable<T> collection)
    {
        if (collection is ISet<T> set)
            return set.Contains(expected) ? 0 : -1;
        if (collection is IReadOnlySet<T> readOnlySet)
            return readOnlySet.Contains(expected) ? 0 : -1;
        int index = 0;
        foreach (T item in collection)
        {
            if (AreEqual(item, expected))
                return index;
            index++;
        }
        return -1;
    }

    private static int IndexOf<T>(IEnumerable<T> collection, Predicate<T> filter)
    {
        int index = 0;
        foreach (T item in collection)
        {
            if (filter(item))
                return index;
            index++;
        }
        return -1;
    }

    private static bool HasItem(IEnumerable collection)
    {
        IEnumerator enumerator = collection.GetEnumerator();
        try
        {
            return enumerator.MoveNext();
        }
        finally
        {
            (enumerator as IDisposable)?.Dispose();
        }
    }

    private static T SingleOf<T>(IEnumerable<T> collection, Predicate<T>? predicate)
    {
        int matches = 0;
        T found = default!;
        foreach (T item in collection)
        {
            if (predicate is not null && !predicate(item))
                continue;
            if (++matches == 1)
                found = item;
        }

        string what = predicate is null ? "items" : "matching items";
        return matches switch
        {
            1 => found,
            0 => throw Failure(
                "Single",
                "The collection did not contain any " + what,
                "Collection: " + ValueFormatter.Format(collection)
            ),
            _ => throw Failure(
                "Single",
                "The collection contained " + Number(matches) + " " + what,
                "Collection: " + ValueFormatter.Format(collection)
            ),
        };
    }

    private static AssertionFailedException NotFound<T>(string reason, T expected, IEnumerable collection) =>
        Failure(
            "Contains",
            reason,
            "Collection: " + ValueFormatter.Format(collection),
            "Not found:  " + ValueFormatter.Format(expected)
        );

    private static AssertionFailedException Found<T>(string reason, int? index, T expected, IEnumerable collection) =>
        Failure(
            "DoesNotContain",
            index is null ? reason : reason + " at index " + Number(index.Value),
            "Collection: " + ValueFormatter.Format(collection),
            "Found:      " + ValueFormatter.Format(expected)
        );

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Indent(string text, string indent) => text.Replace("\n", "\n" + indent, StringComparison.Ordinal);
}
