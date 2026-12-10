using Darkraise.Data.Drivers;

namespace Darkraise.Tests.Data.Saving.Fakes;

/// <summary>A transaction of a <see cref="ScriptedConnection"/>; COMMIT and ROLLBACK each take a script step.</summary>
public sealed class ScriptedTransaction : DatabaseTransaction
{
    private readonly ScriptedConnection connection;

    internal ScriptedTransaction(ScriptedConnection connection) => this.connection = connection;

    internal override bool IsLost => Lost;

    /// <summary>Whether a <see cref="ScriptStep.FailLosingTransaction"/> step ended the transaction on the server.</summary>
    internal bool Lost { get; set; }

    public override ValueTask CommitAsync(CancellationToken cancellationToken = default) =>
        connection.EndTransactionAsync(this, commit: true, cancellationToken);

    public override ValueTask RollbackAsync(CancellationToken cancellationToken = default) =>
        connection.EndTransactionAsync(this, commit: false, cancellationToken);

    public override ValueTask DisposeAsync() => connection.DisposeTransactionAsync(this);
}
