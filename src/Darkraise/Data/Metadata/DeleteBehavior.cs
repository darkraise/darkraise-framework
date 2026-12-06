using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata;

/// <summary>
/// What deleting a principal, or severing a dependent from it, does to the dependents of a relationship: EF Core's values
/// in EF Core's order. The tracker applies it to tracked dependents; the schema maps it to the foreign key's
/// <c>ON DELETE</c> action.
/// </summary>
[Experimental("DRDATA001")]
public enum DeleteBehavior
{
    /// <summary>
    /// The default of an optional relationship: tracked dependents get a null foreign key; the database is left to refuse
    /// a delete that untracked dependents still reference.
    /// </summary>
    ClientSetNull,

    /// <summary>Tracked dependents get a null foreign key, and the database refuses to delete a referenced principal.</summary>
    Restrict,

    /// <summary>Tracked dependents get a null foreign key, and the database sets untracked ones to null.</summary>
    SetNull,

    /// <summary>The default of a required relationship: tracked dependents are deleted, and so are untracked ones by the database.</summary>
    Cascade,

    /// <summary>Tracked dependents are deleted; the database is left to refuse a delete that untracked dependents still reference.</summary>
    ClientCascade,

    /// <summary>Tracked dependents get a null foreign key; the database is left to refuse a delete that untracked dependents still reference.</summary>
    NoAction,

    /// <summary>Nothing changes tracked dependents, and the database is left to refuse a delete that dependents still reference.</summary>
    ClientNoAction,
}
