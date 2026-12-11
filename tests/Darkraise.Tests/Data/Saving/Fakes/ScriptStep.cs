using Darkraise.Data.Drivers;

namespace Darkraise.Tests.Data.Saving.Fakes;

/// <summary>One statement's answer: its row count, the rows it returns and the key it reports generating.</summary>
public sealed record StatementResult(long RowsAffected, object?[][]? Returning = null, long LastInsertId = 0);

/// <summary>The scripted answer to one round trip, taken from the source's queue in order.</summary>
public abstract record ScriptStep
{
    private protected ScriptStep() { }

    /// <summary>One result per statement of the round trip.</summary>
    public static ScriptStep Rows(params StatementResult[] results) => new RowsStep(results, BrokenAfter: false);

    /// <summary>As <see cref="Rows"/>, and the connection reports broken once the results are read.</summary>
    public static ScriptStep RowsThenBroken(params StatementResult[] results) => new RowsStep(results, BrokenAfter: true);

    /// <summary>Answers <paramref name="completedStatements"/> statements (one row affected each), then throws.</summary>
    public static ScriptStep Fail(DatabaseException error, int completedStatements = 0) =>
        new FailStep(error, completedStatements);

    /// <summary>
    /// As <see cref="Fail"/>, and the open transaction is lost, as MySQL's is after a deadlock: every later command is
    /// refused and the commit fails until a rollback.
    /// </summary>
    public static ScriptStep FailLosingTransaction(DatabaseException error, int completedStatements = 0) =>
        new FailStep(error, completedStatements) { LosesTransaction = true };

    /// <summary>As <see cref="Fail"/>, and the connection is broken whatever the error's type.</summary>
    public static ScriptStep FailBreaking(DatabaseException error, int completedStatements = 0) =>
        new FailStep(error, completedStatements) { Breaks = true };

    /// <summary>Every statement of the round trip succeeds and affects no row: COMMIT, ROLLBACK, savepoints.</summary>
    public static ScriptStep Ok() => new OkStep();

    /// <summary>Never answers; the round trip ends when the caller's token is cancelled.</summary>
    public static ScriptStep BlockUntilCancelled() => new BlockUntilCancelledStep();

    /// <summary>
    /// Signals <paramref name="reached"/> when the round trip arrives, waits for <paramref name="release"/>, then answers
    /// <paramref name="then"/>.
    /// </summary>
    public static ScriptStep Block(Task release, ScriptStep then, TaskCompletionSource? reached = null) =>
        new BlockStep(release, then, reached);

    /// <summary>Cancels <paramref name="source"/>, then answers <paramref name="then"/>.</summary>
    public static ScriptStep CancelThen(CancellationTokenSource source, ScriptStep then) => new CancelThenStep(source, then);

    /// <summary>
    /// Returns a reader that keeps <paramref name="answer"/> buffered: a read whose token is cancelled throws a bare
    /// <see cref="OperationCanceledException"/> and changes nothing; a read with a live token goes on with the answer.
    /// </summary>
    public static ScriptStep BareCancelBuffered(ScriptStep answer) => new BareCancelStep(answer);

    /// <summary>Throws <paramref name="error"/> in place of an answer, as the driver throws a cancel the server answered.</summary>
    public static ScriptStep Throw(Exception error) => new ThrowStep(error);

    internal sealed record ThrowStep(Exception Error) : ScriptStep;

    internal sealed record RowsStep(StatementResult[] Results, bool BrokenAfter) : ScriptStep;

    internal sealed record FailStep(DatabaseException Error, int CompletedStatements) : ScriptStep
    {
        public bool LosesTransaction { get; init; }

        public bool Breaks { get; init; }
    }

    internal sealed record OkStep : ScriptStep;

    internal sealed record BlockUntilCancelledStep : ScriptStep;

    internal sealed record BlockStep(Task Release, ScriptStep Then, TaskCompletionSource? Reached) : ScriptStep;

    internal sealed record CancelThenStep(CancellationTokenSource Source, ScriptStep Then) : ScriptStep;

    internal sealed record BareCancelStep(ScriptStep Answer) : ScriptStep;
}
