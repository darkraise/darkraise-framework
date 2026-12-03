using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data;

/// <summary>
/// One run of a delegate under the retrying strategy. The strategy sets it for the delegate's flow and ends it when the
/// delegate returns or throws, so a flow that outlives the delegate is no longer inside (spec §3.9, decision 17).
/// </summary>
[Experimental("DRDATA001")]
internal sealed class ExecutionAttempt
{
    private readonly Lock gate = new();
    private readonly List<ContextTransaction> saved = [];
    private volatile bool ended;

    /// <summary>The attempt of the current flow, or null outside any delegate of the retrying strategy.</summary>
    public static AsyncLocal<ExecutionAttempt?> Current { get; } = new();

    /// <summary>True for a flow inside a delegate that has not returned or thrown yet.</summary>
    public static bool IsInside => Current.Value is { Ended: false };

    public bool Ended => ended;

    public void End() => ended = true;

    /// <summary>Records that a context accepted a save inside <paramref name="transaction"/> during this attempt.</summary>
    public void Accepted(ContextTransaction transaction)
    {
        lock (gate)
        {
            if (!saved.Contains(transaction))
                saved.Add(transaction);
        }
    }

    /// <summary>
    /// True when a context that accepted a save in this attempt is undisposed and that transaction did not commit: its
    /// tracker holds entities the database does not, so the delegate must not run again.
    /// </summary>
    public bool HasOutlivingSave()
    {
        lock (gate)
            return saved.Exists(transaction => !transaction.Committed && !transaction.Owner.Context.IsDisposed);
    }
}
