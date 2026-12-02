using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;

namespace Darkraise.Data;

/// <summary>
/// A save whose statement affected a number of rows other than one: the row was changed or deleted since it was read,
/// or a trigger or rule stopped the write. Nothing of the save was written.
/// </summary>
[Experimental("DRDATA001")]
public sealed class DbUpdateConcurrencyException : DbUpdateException
{
    internal DbUpdateConcurrencyException(
        string message,
        IReadOnlyList<EntityEntry> entries,
        bool isTransient,
        bool outcomeUnknown,
        Exception? innerException
    )
        : base(message, entries, isTransient, outcomeUnknown, innerException) { }
}
