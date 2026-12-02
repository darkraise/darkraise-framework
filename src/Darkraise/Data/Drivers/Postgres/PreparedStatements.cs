using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Data.Drivers.Postgres;

// A connection's auto-prepared statements, kept across pool returns. A statement (SQL text plus parameter type OIDs)
// used minUsages times is prepared under a generated name, never reused; at most capacity are kept, least recently used
// evicted. An entry is prepared only once its ParseComplete is read: until then it is pending, and a pending entry the
// pipeline's answer never confirmed (the server skipped its Parse after an earlier error) is dropped at ReadyForQuery.
// The Close of an evicted or dropped statement leads the next pipeline, so a later error in it cannot skip the Close.
[Experimental("DRDATA001")]
internal sealed class PreparedStatements
{
    private readonly int _capacity;
    private readonly int _minUsages;
    private readonly int _candidateCapacity;
    private readonly Dictionary<string, PreparedStatement> _bySql = new(StringComparer.Ordinal);

    // Prepared and pending entries, most recently used first.
    private readonly LinkedList<PreparedStatement> _prepared = new();

    // Entries still counting their uses, most recently used first; bounded so one-off statements cannot grow it.
    private readonly LinkedList<PreparedStatement> _candidates = new();
    private readonly List<string> _closes = [];
    private long _nextName;

    public PreparedStatements(int capacity, int minUsages)
    {
        _capacity = capacity;
        _minUsages = minUsages;
        _candidateCapacity = capacity * 4;
    }

    // Prepared and pending entries.
    public int Count => _prepared.Count;

    // Statement names whose Close must lead the next pipeline.
    public IReadOnlyList<string> Closes => _closes;

    // Decides how the pipeline numbered pipeline sends one statement. No entry the same pipeline uses is evicted.
    public StatementPlan Plan(string sql, ReadOnlySpan<uint> types, long pipeline)
    {
        if (_capacity == 0)
        {
            return default;
        }

        PreparedStatement statement = Find(sql, types) ?? AddCandidate(sql, types);
        statement.Pipeline = pipeline;
        switch (statement.State)
        {
            case StatementState.Prepared:
                MoveToFront(_prepared, statement);
                return new StatementPlan(StatementPlanKind.Prepared, statement);
            case StatementState.Pending:
                // Prepared earlier in this pipeline and not confirmed yet.
                return default;
        }

        statement.Usages++;
        MoveToFront(_candidates, statement);
        if (statement.Usages < _minUsages || (_prepared.Count >= _capacity && !EvictLeastRecentlyUsed(pipeline)))
        {
            return default;
        }

        _candidates.Remove(statement.Node);
        _prepared.AddFirst(statement.Node);
        statement.State = StatementState.Pending;
        statement.Name = "_dr" + _nextName.ToString(CultureInfo.InvariantCulture);
        _nextName++;
        return new StatementPlan(StatementPlanKind.Prepare, statement);
    }

    // The server read the statement's Parse.
    public static void Confirm(PreparedStatement statement) => statement.State = StatementState.Prepared;

    // The pipeline ended without the statement's ParseComplete: the server never created it.
    public void Abandon(PreparedStatement statement)
    {
        if (statement.State == StatementState.Pending)
        {
            Remove(statement);
        }
    }

    // The server no longer runs the statement as prepared (26000, or 0A000 from RevalidateCachedQuery).
    public void Drop(PreparedStatement statement)
    {
        if (statement.State == StatementState.Prepared)
        {
            Remove(statement);
            _closes.Add(statement.Name!);
        }
    }

    public void ClosesWritten() => _closes.Clear();

    private static void MoveToFront(LinkedList<PreparedStatement> list, PreparedStatement statement)
    {
        if (list.First != statement.Node)
        {
            list.Remove(statement.Node);
            list.AddFirst(statement.Node);
        }
    }

    private PreparedStatement? Find(string sql, ReadOnlySpan<uint> types)
    {
        _bySql.TryGetValue(sql, out PreparedStatement? statement);
        while (statement is not null && !statement.Types.AsSpan().SequenceEqual(types))
        {
            statement = statement.NextWithSql;
        }

        return statement;
    }

    private PreparedStatement AddCandidate(string sql, ReadOnlySpan<uint> types)
    {
        if (_candidates.Count >= _candidateCapacity)
        {
            Unlink(_candidates.Last!.Value);
            _candidates.RemoveLast();
        }

        var statement = new PreparedStatement(sql, types.ToArray());
        _bySql.TryGetValue(sql, out PreparedStatement? head);
        statement.NextWithSql = head;
        _bySql[sql] = statement;
        _candidates.AddFirst(statement.Node);
        return statement;
    }

    private bool EvictLeastRecentlyUsed(long pipeline)
    {
        for (LinkedListNode<PreparedStatement>? node = _prepared.Last; node is not null; node = node.Previous)
        {
            PreparedStatement statement = node.Value;
            if (statement.State == StatementState.Prepared && statement.Pipeline != pipeline)
            {
                Remove(statement);
                _closes.Add(statement.Name!);
                return true;
            }
        }

        return false;
    }

    private void Remove(PreparedStatement statement)
    {
        _prepared.Remove(statement.Node);
        Unlink(statement);
        statement.State = StatementState.Removed;
    }

    private void Unlink(PreparedStatement statement)
    {
        PreparedStatement head = _bySql[statement.Sql];
        if (head == statement)
        {
            if (statement.NextWithSql is null)
            {
                _bySql.Remove(statement.Sql);
            }
            else
            {
                _bySql[statement.Sql] = statement.NextWithSql;
            }

            return;
        }

        while (head.NextWithSql != statement)
        {
            head = head.NextWithSql!;
        }

        head.NextWithSql = statement.NextWithSql;
    }
}

[Experimental("DRDATA001")]
internal enum StatementState
{
    Candidate,
    Pending,
    Prepared,
    Removed,
}

[Experimental("DRDATA001")]
internal enum StatementPlanKind
{
    // Parse and Describe (portal) on the unnamed statement.
    Unnamed,

    // Parse and Describe (statement) under the entry's name, then Bind to it.
    Prepare,

    // Bind to the entry's name; its RowDescription is the cached one.
    Prepared,
}

[Experimental("DRDATA001")]
internal readonly record struct StatementPlan(StatementPlanKind Kind, PreparedStatement? Statement);

[Experimental("DRDATA001")]
internal sealed class PreparedStatement
{
    public PreparedStatement(string sql, uint[] types)
    {
        Sql = sql;
        Types = types;
        Node = new LinkedListNode<PreparedStatement>(this);
    }

    public string Sql { get; }

    public uint[] Types { get; }

    public LinkedListNode<PreparedStatement> Node { get; }

    public StatementState State { get; set; }

    public int Usages { get; set; }

    public string? Name { get; set; }

    // The statement's result columns from its Describe, column names included; empty for NoData.
    public ColumnDescription[] Columns { get; set; } = [];

    // The last pipeline that used the entry.
    public long Pipeline { get; set; }

    // The next entry with the same SQL text and other parameter types.
    public PreparedStatement? NextWithSql { get; set; }
}
