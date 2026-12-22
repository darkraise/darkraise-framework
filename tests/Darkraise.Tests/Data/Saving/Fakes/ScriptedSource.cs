using Darkraise.Data.Drivers;

namespace Darkraise.Tests.Data.Saving.Fakes;

/// <summary>
/// A driver source that answers each round trip from a queue of <see cref="ScriptStep"/>s and records what was sent.
/// A <c>BeginTransactionAsync</c> costs no round trip: its BEGIN is recorded at the head of the next one.
/// </summary>
public sealed class ScriptedSource : DatabaseSource
{
    private readonly Lock gate = new();
    private readonly Queue<ScriptStep> script = new();
    private readonly List<IReadOnlyList<string>> sent = [];
    private readonly List<IReadOnlyList<(ScalarKind Kind, object? Value)>> parameters = [];
    private readonly List<string> unseen = [];
    private int rented;
    private int returned;
    private int reads;

    public ScriptedSource(params ScriptStep[] steps)
        : base(new DatabaseLimits()) => Enqueue(steps);

    /// <summary>The round trips sent, each the SQL of its statements in order.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Sent
    {
        get
        {
            lock (gate)
                return [.. sent];
        }
    }

    public int RoundTrips
    {
        get
        {
            lock (gate)
                return sent.Count;
        }
    }

    /// <summary>The parameters of each statement sent (BEGIN, COMMIT and ROLLBACK excluded), in order.</summary>
    public IReadOnlyList<IReadOnlyList<(ScalarKind Kind, object? Value)>> Parameters
    {
        get
        {
            lock (gate)
                return [.. parameters];
        }
    }

    /// <summary>The texts the context marked as ones that may commit a part unseen, in order.</summary>
    public IReadOnlyList<string> Unseen
    {
        get
        {
            lock (gate)
                return [.. unseen];
        }
    }

    internal void RecordUnseen(string sql)
    {
        lock (gate)
            unseen.Add(sql);
    }

    public int Rented => Volatile.Read(ref rented);

    public int Returned => Volatile.Read(ref returned);

    public int InUse => Rented - Returned;

    /// <summary>The steps not answered yet.</summary>
    public int Remaining
    {
        get
        {
            lock (gate)
                return script.Count;
        }
    }

    public void Enqueue(params ScriptStep[] steps)
    {
        lock (gate)
        {
            foreach (ScriptStep step in steps)
                script.Enqueue(step);
        }
    }

    /// <summary>When set, cancelled whenever a connection creates a batch: after the save's last token check, before its write.</summary>
    public CancellationTokenSource? CancelOnBatch { get; set; }

    /// <summary>The number of <c>ReadAsync</c> calls on every reader.</summary>
    public int Reads => Volatile.Read(ref reads);

    /// <summary>When set, each <c>ReadAsync</c> awaits it, given the call's number counted from 1, before it reads.</summary>
    public Func<int, Task>? BeforeRead { get; set; }

    /// <summary>When set, cancelled as a connection is asked for: a cancel while the caller waits for its connection.</summary>
    public CancellationTokenSource? CancelOnOpen { get; set; }

    /// <summary>When set, every rent throws it, as a pool that cannot open a connection.</summary>
    public DatabaseException? RentFailure { get; set; }

    /// <summary>When set, the next reader's <c>DisposeAsync</c> throws it once, as a drain that met an error.</summary>
    public Exception? DisposeFailure { get; set; }

    internal Exception? TakeDisposeFailure()
    {
        lock (gate)
        {
            Exception? failure = DisposeFailure;
            DisposeFailure = null;
            return failure;
        }
    }

    public override ValueTask<DatabaseConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        CancelOnOpen?.Cancel();
        cancellationToken.ThrowIfCancellationRequested();
        if (RentFailure is { } failure)
            throw failure;
        Interlocked.Increment(ref rented);
        return new ValueTask<DatabaseConnection>(new ScriptedConnection(this));
    }

    public override ValueTask DisposeAsync() => default;

    internal void Return() => Interlocked.Increment(ref returned);

    internal int CountRead() => Interlocked.Increment(ref reads);

    // Records the round trip and takes its answer in one step, so concurrent round trips pair up with their answers.
    internal ScriptStep Send(
        IReadOnlyList<string> sql,
        IEnumerable<IReadOnlyList<(ScalarKind Kind, object? Value)>> statementParameters
    )
    {
        lock (gate)
        {
            sent.Add(sql);
            parameters.AddRange(statementParameters);
            return script.Count > 0
                ? script.Dequeue()
                : throw new InvalidOperationException(
                    $"The script has no step left for the round trip {string.Join("; ", sql)}."
                );
        }
    }
}
