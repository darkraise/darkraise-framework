using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

/// <summary>
/// Reads an uncomposed raw SQL text by column name: the text chooses its own column order, so each execution maps the
/// element's columns to the reader's ordinals by exact, case-sensitive name. Shapers stay ordinal-fixed and shared; the
/// binder keeps the shaper of the last layout it saw and replaces it, never changes it, when the layout changes.
/// </summary>
/// <param name="dialect">The provider's dialect, whose quoting a missing column's advice writes.</param>
/// <param name="columnNames">The element's columns, in the order its projection reads them (ordinal 0 first).</param>
/// <param name="createShaper">The shaper reading column <c>i</c> at the reader's ordinal <c>ordinals[i]</c>.</param>
[Experimental("DRDATA001")]
internal sealed class RawBinder(SqlDialect dialect, string[] columnNames, Func<int[], object> createShaper)
{
    private Layout? last;

    /// <summary>The shaper for <paramref name="reader"/>'s columns.</summary>
    /// <param name="reader">A reader positioned before its first row.</param>
    /// <returns>A shaper of the element type.</returns>
    /// <exception cref="InvalidOperationException">A column is missing from the result or appears in it more than once.</exception>
    public object ShaperFor(RowReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        Layout? known = Volatile.Read(ref last);
        if (known is not null && known.Matches(reader))
            return known.Shaper;

        string[] names = new string[reader.FieldCount];
        for (int i = 0; i < names.Length; i++)
            names[i] = reader.GetFieldName(i);
        var layout = new Layout(names, createShaper(Bind(names)));
        Volatile.Write(ref last, layout);
        return layout.Shaper;
    }

    /// <summary><paramref name="plan"/> reading column <c>i</c> at <c>ordinals[i]</c> instead.</summary>
    /// <param name="plan">A plan reading the element's columns from ordinal 0 on.</param>
    /// <param name="ordinals">The reader's ordinal of each of the element's columns.</param>
    /// <returns>The remapped plan.</returns>
    public static ProjectionPlan Remap(ProjectionPlan plan, int[] ordinals) =>
        plan switch
        {
            EntityProjection entity => entity with { Ordinals = [.. entity.Ordinals.Select(ordinal => ordinals[ordinal])] },
            ScalarProjection scalar => scalar with { Ordinal = ordinals[scalar.Ordinal] },
            NewProjection creation => creation with
            {
                Arguments = [.. creation.Arguments.Select(argument => Remap(argument, ordinals))],
                Bindings = [.. creation.Bindings.Select(binding => (binding.Property, Remap(binding.Value, ordinals)))],
            },
            _ => throw new UnreachableException(),
        };

    // A column the element does not read may repeat; one it reads must appear exactly once.
    private int[] Bind(string[] names)
    {
        Dictionary<string, int> found = new(StringComparer.Ordinal);
        HashSet<string> repeated = new(StringComparer.Ordinal);
        for (int i = 0; i < names.Length; i++)
        {
            if (!found.TryAdd(names[i], i))
                repeated.Add(names[i]);
        }

        int[] ordinals = new int[columnNames.Length];
        for (int i = 0; i < ordinals.Length; i++)
        {
            string name = columnNames[i];
            if (repeated.Contains(name))
                throw new InvalidOperationException($"The result has the column {name} more than once.");
            ordinals[i] = found.TryGetValue(name, out int ordinal)
                ? ordinal
                : throw new InvalidOperationException(
                    dialect.FoldsUnquotedAliases
                        ? $"The result has no column named {name}; {dialect.ProductName} folds an unquoted alias to lower case, so write AS {dialect.Quote(name)}."
                        : $"The result has no column named {name}; select it with AS {dialect.Quote(name)}, in the same case."
                );
        }
        return ordinals;
    }

    private sealed record Layout(string[] Names, object Shaper)
    {
        public bool Matches(RowReader reader)
        {
            if (reader.FieldCount != Names.Length)
                return false;
            for (int i = 0; i < Names.Length; i++)
            {
                if (!string.Equals(reader.GetFieldName(i), Names[i], StringComparison.Ordinal))
                    return false;
            }
            return true;
        }
    }
}
