using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

/// <summary>
/// The texts of a template whose lists are written as one placeholder per element (owner decision 5, spec A18-A19): each
/// list padded to the next power of two, its extra places repeating its last value, so a shape has few texts and the
/// server few prepared statements. A text whose padded lists would pass the placeholder limit is written at the exact
/// lengths; one whose exact lengths pass it sends its longest lists as one parameter each, where the dialect can
/// (<see cref="SqlDialect.PackList"/>), and is refused before any I/O otherwise.
/// </summary>
[Experimental("DRDATA001")]
internal static class PaddedLists
{
    /// <summary>
    /// The most placeholders a MySQL statement takes, whose binary protocol counts them in two bytes; another provider's
    /// limit is <see cref="SqlDialect.MaxPlaceholders"/>.
    /// </summary>
    public const int MaxPlaceholders = ushort.MaxValue;

    /// <summary>The most finished texts one template keeps.</summary>
    public const int Capacity = 16;

    /// <summary>
    /// The text of <paramref name="template"/> for the lengths of <paramref name="slots"/>'s lists, from the template's
    /// cache of the last <see cref="Capacity"/> texts used.
    /// </summary>
    /// <exception cref="NotSupportedException">A statement would pass <see cref="SqlDialect.MaxPlaceholders"/>.</exception>
    public static QueryText Finish(QueryText template, ReadOnlySpan<object?> slots, SqlDialect dialect)
    {
        List<int> key = [];
        key.AddRange(Lengths(template.Parameters, template.Lists, slots, dialect));
        SplitText? split = template.Split;
        for (int i = 0; i < (split?.Lists.Count ?? 0); i++)
            key.AddRange(Lengths(split!.Statements[i].Parameters, split.Lists[i], slots, dialect));
        int[] lengths = [.. key];
        return template.Finished.GetOrAdd(lengths, () => Build(template, lengths, dialect));
    }

    /// <summary>One statement written for the lengths of <paramref name="slots"/>'s lists, with no cache.</summary>
    /// <exception cref="NotSupportedException">The statement would pass <see cref="SqlDialect.MaxPlaceholders"/>.</exception>
    public static (string Sql, IReadOnlyList<ParameterPlan> Parameters) Statement(
        string sql,
        IReadOnlyList<ParameterPlan> parameters,
        IReadOnlyList<SqlListHole> lists,
        ReadOnlySpan<object?> slots,
        SqlDialect dialect
    ) =>
        lists.Count == 0 ? (sql, parameters) : Write(sql, parameters, lists, Lengths(parameters, lists, slots, dialect), dialect);

    private static QueryText Build(QueryText template, int[] lengths, SqlDialect dialect)
    {
        int offset = template.Lists.Count;
        (string sql, IReadOnlyList<ParameterPlan> parameters) = Write(
            template.Sql,
            template.Parameters,
            template.Lists,
            lengths.AsSpan(0, offset),
            dialect
        );
        SplitText? split = template.Split;
        if (split is { Lists.Count: > 0 })
        {
            List<(string, IReadOnlyList<ParameterPlan>)> statements = [];
            for (int i = 0; i < split.Statements.Count; i++)
            {
                IReadOnlyList<SqlListHole> lists = split.Lists[i];
                (string text, IReadOnlyList<ParameterPlan> plans) = split.Statements[i];
                statements.Add(Write(text, plans, lists, lengths.AsSpan(offset, lists.Count), dialect));
                offset += lists.Count;
            }
            split = new SplitText(statements, split.Shaper);
        }
        return new QueryText(sql, parameters, template.Shaper, template.PagingWarning)
        {
            Binder = template.Binder,
            IncludeWarning = template.IncludeWarning,
            CollectionWarning = template.CollectionWarning,
            Split = split,
        };
    }

    private static int[] Lengths(
        IReadOnlyList<ParameterPlan> parameters,
        IReadOnlyList<SqlListHole> lists,
        ReadOnlySpan<object?> slots,
        SqlDialect dialect
    )
    {
        var exact = new int[lists.Count];
        for (int i = 0; i < lists.Count; i++)
            exact[i] = parameters[lists[i].Placeholder].Length(slots);
        long needed = Placeholders(parameters.Count, lists, exact);
        if (needed > dialect.MaxPlaceholders && dialect.PackList() is not null)
            Pack(parameters, lists, slots, dialect, exact);
        if (Placeholders(parameters.Count, lists, exact) > dialect.MaxPlaceholders)
        {
            throw new NotSupportedException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{dialect.ProductName} takes at most {dialect.MaxPlaceholders:N0} placeholders in a statement, and the lists of this query's Contains need {needed:N0}; split the list or filter through a table."
                )
            );
        }
        int[] padded = [.. exact.Select(length => length <= 0 ? length : (int)BitOperations.RoundUpToPowerOf2((uint)length))];
        return Placeholders(parameters.Count, lists, padded) <= dialect.MaxPlaceholders ? padded : exact;
    }

    // Replaces the longest lists' lengths by their groups, negated, until the statement fits.
    private static void Pack(
        IReadOnlyList<ParameterPlan> parameters,
        IReadOnlyList<SqlListHole> lists,
        ReadOnlySpan<object?> slots,
        SqlDialect dialect,
        int[] lengths
    )
    {
        while (Placeholders(parameters.Count, lists, lengths) > dialect.MaxPlaceholders && lengths.Max() > 1)
        {
            int placeholder = lists[Array.IndexOf(lengths, lengths.Max())].Placeholder;
            // The parameters were checked already, so no value is refused here for a reason a message would quote.
            int groups = parameters[placeholder].Pack(dialect, slots, sensitive: false).Groups;
            for (int i = 0; i < lengths.Length; i++)
            {
                if (lists[i].Placeholder == placeholder)
                    lengths[i] = -groups;
            }
        }
    }

    private static long Placeholders(int count, IReadOnlyList<SqlListHole> lists, int[] lengths)
    {
        long total = count;
        // A numbered list that the text reads twice is one parameter list.
        HashSet<int> counted = [];
        for (int i = 0; i < lists.Count; i++)
        {
            if (counted.Add(lists[i].Placeholder))
                total += lengths[i] < 0 ? 0 : lengths[i] - 1 - (lengths[i] == 0 ? lists[i].ItemHoles : 0);
        }
        return total;
    }

    private static (string, IReadOnlyList<ParameterPlan>) Write(
        string sql,
        IReadOnlyList<ParameterPlan> parameters,
        IReadOnlyList<SqlListHole> lists,
        ReadOnlySpan<int> lengths,
        SqlDialect dialect
    )
    {
        var plans = new ParameterPlan?[parameters.Count];
        for (int i = 0; i < plans.Length; i++)
            plans[i] = parameters[i];
        for (int i = 0; i < lists.Count; i++)
        {
            SqlListHole list = lists[i];
            if (lengths[i] > 0)
            {
                plans[list.Placeholder] = parameters[list.Placeholder] with { PaddedLength = lengths[i] };
                continue;
            }
            if (lengths[i] < 0)
            {
                plans[list.Placeholder] = parameters[list.Placeholder] with { PackedBy = dialect, PackedGroups = -lengths[i] };
                continue;
            }
            for (int hole = list.Placeholder - list.ItemHoles; hole <= list.Placeholder; hole++)
                plans[hole] = null;
        }
        return (dialect.FinishLists(sql, lists, lengths), [.. plans.OfType<ParameterPlan>()]);
    }
}

/// <summary>The finished texts of one template, keyed by their lists' lengths: the last <see cref="PaddedLists.Capacity"/> used.</summary>
[Experimental("DRDATA001")]
internal sealed class FinishedTexts
{
    private readonly Lock gate = new();
    private readonly LinkedList<(int[] Lengths, QueryText Text)> recent = new();

    /// <summary>The text of <paramref name="lengths"/>, built by <paramref name="build"/> when the cache does not hold it.</summary>
    public QueryText GetOrAdd(int[] lengths, Func<QueryText> build)
    {
        lock (gate)
        {
            if (Touch(lengths) is { } cached)
                return cached;
        }
        QueryText text = build();
        lock (gate)
        {
            // Another thread may have built the same text meanwhile: the cache keeps one.
            if (Touch(lengths) is { } raced)
                return raced;
            recent.AddFirst((lengths, text));
            if (recent.Count > PaddedLists.Capacity)
                recent.RemoveLast();
        }
        return text;
    }

    private QueryText? Touch(int[] lengths)
    {
        for (LinkedListNode<(int[] Lengths, QueryText Text)>? node = recent.First; node is not null; node = node.Next)
        {
            if (node.Value.Lengths.AsSpan().SequenceEqual(lengths))
            {
                recent.Remove(node);
                recent.AddFirst(node);
                return node.Value.Text;
            }
        }
        return null;
    }
}
