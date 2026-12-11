using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Data.Drivers;

namespace Darkraise.Tests.Data.Saving.Fakes;

/// <summary>
/// Reads a step's results, one per statement. Column names come from the statement's SQL (its select list or its
/// RETURNING list), as a server names them; each getter returns the row's value only when it is of the getter's type,
/// and throws a value that is an exception.
/// </summary>
public sealed partial class ScriptedReader : RowReader
{
    private readonly ScriptedConnection connection;
    private readonly IReadOnlyList<ScriptedStatement> statements;
    private readonly StatementResult[] results;
    private readonly DatabaseException? failure;
    private readonly bool brokenAfter;
    private int result;
    private int row = -1;
    private long recordsAffected = -1;
    private bool finished;
    private string[] names;

    internal ScriptedReader(
        ScriptedConnection connection,
        IReadOnlyList<ScriptedStatement> statements,
        StatementResult[] results,
        DatabaseException? failure,
        bool brokenAfter
    )
    {
        if (failure is null && results.Length != statements.Count)
        {
            throw new InvalidOperationException(
                $"The script answers {results.Length} statements of a round trip of {statements.Count}."
            );
        }
        this.connection = connection;
        this.statements = statements;
        this.results = results;
        this.failure = failure;
        this.brokenAfter = brokenAfter;
        names = result < results.Length ? ColumnNames(statements[result].Sql) : [];
    }

    internal bool ThrowOnCancelledRead { get; set; }

    public override int FieldCount => names.Length;

    public override long RecordsAffected => recordsAffected;

    public override long LastInsertId => result < results.Length ? results[result].LastInsertId : 0;

    public override ValueTask<bool> ReadAsync(CancellationToken cancellationToken = default)
    {
        CheckCancelled(cancellationToken);
        int read = connection.Source.CountRead();
        return connection.Source.BeforeRead is { } before ? ReadAfterAsync(before(read)) : new(Read());
    }

    private async ValueTask<bool> ReadAfterAsync(Task before)
    {
        await before;
        return Read();
    }

    private bool Read()
    {
        if (finished)
            return false;
        if (result == results.Length)
            throw Fail();
        object?[][] rows = results[result].Returning ?? [];
        if (row + 1 < rows.Length)
        {
            row++;
            return true;
        }
        row = rows.Length;
        recordsAffected = results[result].RowsAffected;
        return false;
    }

    public override ValueTask<bool> NextResultAsync(CancellationToken cancellationToken = default)
    {
        CheckCancelled(cancellationToken);
        if (finished)
            return new(false);
        if (result == results.Length)
            throw Fail();
        if (failure is null && result == results.Length - 1)
        {
            Finish();
            return new(false);
        }
        result++;
        row = -1;
        recordsAffected = -1;
        if (result == results.Length)
            throw Fail();
        names = ColumnNames(statements[result].Sql);
        return new(true);
    }

    public override string GetFieldName(int ordinal) => names[Checked(ordinal)];

    [SuppressMessage("Usage", "CA2201", Justification = "RowReader.GetOrdinal documents IndexOutOfRangeException.")]
    public override int GetOrdinal(string name)
    {
        int exact = Array.IndexOf(names, name);
        if (exact >= 0)
            return exact;
        for (int i = 0; i < names.Length; i++)
        {
            if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        throw new IndexOutOfRangeException($"No column is named {name}.");
    }

    public override bool IsNull(int ordinal) => Row()[Checked(ordinal)] is null;

    public override bool GetBoolean(int ordinal) => Get<bool>(ordinal);

    public override short GetInt16(int ordinal) => Get<short>(ordinal);

    public override int GetInt32(int ordinal) => Get<int>(ordinal);

    public override long GetInt64(int ordinal) => Get<long>(ordinal);

    public override float GetSingle(int ordinal) => Get<float>(ordinal);

    public override double GetDouble(int ordinal) => Get<double>(ordinal);

    public override decimal GetDecimal(int ordinal) => Get<decimal>(ordinal);

    public override string GetString(int ordinal) => Get<string>(ordinal);

    public override byte[] GetBytes(int ordinal) => Get<byte[]>(ordinal);

    public override Guid GetGuid(int ordinal) => Get<Guid>(ordinal);

    public override DateOnly GetDateOnly(int ordinal) => Get<DateOnly>(ordinal);

    public override TimeOnly GetTimeOnly(int ordinal) => Get<TimeOnly>(ordinal);

    public override DateTime GetDateTime(int ordinal) => Get<DateTime>(ordinal);

    public override DateTimeOffset GetDateTimeOffset(int ordinal) => Get<DateTimeOffset>(ordinal);

    public override TimeSpan GetTimeSpan(int ordinal) => Get<TimeSpan>(ordinal);

    public override ValueTask DisposeAsync()
    {
        Finish();
        return connection.Source.TakeDisposeFailure() is { } failure ? ValueTask.FromException(failure) : default;
    }

    /// <summary>The column names of a select list or a RETURNING list: each item's last quoted identifier.</summary>
    internal static string[] ColumnNames(string sql)
    {
        string list;
        int returning = sql.LastIndexOf(" RETURNING ", StringComparison.Ordinal);
        if (returning >= 0)
            list = sql[(returning + " RETURNING ".Length)..];
        else if (sql.StartsWith("SELECT ", StringComparison.Ordinal))
            return SelectNames(sql["SELECT ".Length..]);
        else
            return [];

        List<string> found = [];
        StringBuilder current = new();
        string? last = null;
        bool quoted = false;
        for (int i = 0; i < list.Length; i++)
        {
            char c = list[i];
            if (quoted)
            {
                if (c != '"')
                    current.Append(c);
                else if (i + 1 < list.Length && list[i + 1] == '"')
                    current.Append(list[++i]);
                else
                {
                    quoted = false;
                    last = current.ToString();
                }
            }
            else if (c == '"')
            {
                quoted = true;
                current.Clear();
            }
            else if (c == ',')
            {
                found.Add(last ?? throw new FormatException($"An item of {list} names no column."));
                last = null;
            }
        }
        found.Add(last ?? throw new FormatException($"An item of {list} names no column."));
        return [.. found];
    }

    // The outermost select list: items split at top-level commas, ending at the top-level FROM or the text's end; a
    // column reference (cast or not) or an aliased item is named, any other expression is ?column?, as PostgreSQL names it.
    private static string[] SelectNames(string text)
    {
        List<string> items = [];
        int depth = 0;
        int start = 0;
        bool quoted = false;
        bool literal = false;
        int end = text.Length;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
                quoted = c != '"';
            else if (literal)
                literal = c != '\'';
            else if (c == '"')
                quoted = true;
            else if (c == '\'')
                literal = true;
            else if (c == '(')
                depth++;
            else if (c == ')')
                depth--;
            else if (depth == 0 && c == ',')
            {
                items.Add(text[start..i].Trim());
                start = i + 1;
            }
            else if (depth == 0 && string.CompareOrdinal(text, i, " FROM ", 0, 6) == 0)
            {
                end = i;
                break;
            }
        }
        items.Add(text[start..end].Trim());
        return [.. items.Select(ItemName)];
    }

    private static string ItemName(string item)
    {
        Match match = ColumnItem().Match(item);
        return match.Success ? match.Groups["name"].Value.Replace("\"\"", "\"", StringComparison.Ordinal) : "?column?";
    }

    [GeneratedRegex("""^(?:"(?:[^"]|"")*"\.)?"(?<name>(?:[^"]|"")*)"(?:::[a-z]+)*$|^.* AS "(?<name>(?:[^"]|"")*)"$""")]
    private static partial Regex ColumnItem();

    private void CheckCancelled(CancellationToken cancellationToken)
    {
        // Bare, as PostgresRowReader.ThrowIfCancelled: the token is not attached and the reader's state is kept.
        if (ThrowOnCancelledRead && cancellationToken.IsCancellationRequested)
            throw new OperationCanceledException();
    }

    private Exception Fail()
    {
        finished = true;
        return connection.Fault(failure!);
    }

    private void Finish()
    {
        finished = true;
        if (brokenAfter)
            connection.MarkBroken();
    }

    private T Get<T>(int ordinal) =>
        Row()[Checked(ordinal)] switch
        {
            null => throw new InvalidCastException($"Column {ordinal} is NULL."),
            T value => value,
            Exception thrown => throw thrown,
            object other => throw new InvalidCastException(
                $"Column {ordinal} holds a {other.GetType().Name}, not a {typeof(T).Name}."
            ),
        };

    private object?[] Row()
    {
        object?[][] rows = result < results.Length ? results[result].Returning ?? [] : [];
        return row >= 0 && row < rows.Length ? rows[row] : throw new InvalidOperationException("No row is current.");
    }

    private int Checked(int ordinal) =>
        ordinal >= 0 && ordinal < names.Length ? ordinal : throw new ArgumentOutOfRangeException(nameof(ordinal));
}
