using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;

namespace Darkraise.Data;

/// <summary>
/// The failure of <c>DbContext.SaveChangesAsync</c>: its inner exception is the cause, and <see cref="Entries"/> the
/// entries it concerns. Unless the message says the save committed, or <see cref="DatabaseException.OutcomeUnknown"/> is true,
/// the save wrote nothing and every entry keeps its state.
/// </summary>
[Experimental("DRDATA001")]
public class DbUpdateException : DatabaseException
{
    internal DbUpdateException(
        string message,
        IReadOnlyList<EntityEntry> entries,
        bool isTransient,
        bool outcomeUnknown,
        Exception? innerException
    )
        : base(message, isTransient, outcomeUnknown, innerException) => Entries = entries;

    /// <summary>The entries of the statement that failed, or every entry of the save when no statement is to blame.</summary>
    public IReadOnlyList<EntityEntry> Entries { get; }

    internal SaveFailureOutcome Outcome { get; init; }
}
