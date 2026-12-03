using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.ChangeTracking;

/// <summary>The state of an entity a context tracks, as EF Core's <c>EntityState</c>.</summary>
[Experimental("DRDATA001")]
public enum EntityState
{
    /// <summary>The context does not track the entity.</summary>
    Detached = 0,

    /// <summary>The entity's values are those the context believes the database holds.</summary>
    Unchanged = 1,

    /// <summary>The entity's row is deleted by the next save.</summary>
    Deleted = 2,

    /// <summary>Some of the entity's values are written by the next save.</summary>
    Modified = 3,

    /// <summary>The entity is inserted by the next save.</summary>
    Added = 4,
}
