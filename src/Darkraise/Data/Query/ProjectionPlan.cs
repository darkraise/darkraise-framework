using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.Query;

/// <summary>How a shaper builds one result from a row, reading the outermost select list by ordinal only.</summary>
/// <param name="Source">What a message names: the printed selector, the operator or the entity type.</param>
[Experimental("DRDATA001")]
internal abstract record ProjectionPlan(string Source);

/// <summary>An entity read from the columns at <see cref="Ordinals"/>, one per mapped property in model order.</summary>
[Experimental("DRDATA001")]
internal sealed record EntityProjection(RuntimeEntityType Type, int[] Ordinals, string Source) : ProjectionPlan(Source)
{
    /// <summary>Whether the entity is read through a LEFT JOIN: a row whose key is NULL holds none, and shapes as null.</summary>
    public bool Optional { get; init; }

    /// <summary>The navigations loaded with the entity from the same row (spec §3.7); empty when it includes none.</summary>
    public IReadOnlyList<IncludePlan> Includes { get; init; } = [];

    /// <summary>
    /// The ordinal of the row number that tells apart the occurrences of an entity the query's joins repeat, each a result
    /// of its own; -1 when the entity occurs once.
    /// </summary>
    public int Occurrence { get; init; } = -1;

    /// <summary>
    /// Whether the includes hold a collection: one entity then spans the consecutive rows that repeat its key, which are
    /// ordered so.
    /// </summary>
    public bool Groups => Includes.Any(include => include.Node.IsCollection || include.Target.Groups);
}

/// <summary>
/// One included navigation of an <see cref="EntityProjection"/>: the target's own projection (optional, with its own
/// includes), the join row a skip navigation crosses, and the owner's <c>Loaded</c> slot of the navigation.
/// </summary>
[Experimental("DRDATA001")]
internal sealed record IncludePlan(IncludeNode Node, EntityProjection Target, EntityProjection? Row, int Slot);

/// <summary>
/// A statement of a split query after the first (spec §3.8): the rows of one collection include, each led by the key of
/// the entity that owns it. <paramref name="Owner"/> is the include node whose entities own the collection, the tree's
/// root for the query's own entities; <paramref name="OwnerKey"/> reads only the owner type's key, from the leading
/// columns; <paramref name="Include"/>'s target carries its reference includes only.
/// </summary>
[Experimental("DRDATA001")]
internal sealed record SplitPlan(IncludeNode Owner, EntityProjection OwnerKey, IncludePlan Include);

/// <summary>A scalar read from the column at <see cref="Ordinal"/> as <see cref="ResultType"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record ScalarProjection(ScalarKind Kind, int Ordinal, Type ResultType, string Source) : ProjectionPlan(Source);

/// <summary>An object built by a constructor from its arguments' plans, then its bound members set.</summary>
[Experimental("DRDATA001")]
internal sealed record NewProjection(
    ConstructorInfo Constructor,
    IReadOnlyList<ProjectionPlan> Arguments,
    IReadOnlyList<(PropertyInfo Property, ProjectionPlan Value)> Bindings,
    Type ResultType,
    string Source
) : ProjectionPlan(Source)
{
    /// <summary>
    /// The columns that tell one result from the next when an argument or a bound value is a
    /// <see cref="CollectionProjection"/>: the result then spans the consecutive rows that repeat them; null otherwise.
    /// </summary>
    public RowIdentity? Identity { get; init; }
}

/// <summary>
/// A sequence in a projection (spec §3.9): its element read from each row whose <see cref="Identity"/> columns are not
/// NULL and differ from every identity the sequence holds, completed to a list, an array or a navigation's collection.
/// </summary>
/// <param name="Element">The element's plan: an <see cref="EntityProjection"/> or a <see cref="ScalarProjection"/>.</param>
/// <param name="Kind">The collection built.</param>
/// <param name="ResultType">The member's type, which the built collection is assignable to.</param>
/// <param name="Identity">The element's identity: the target's key columns, or a row number; hidden columns for a scalar.</param>
/// <param name="Source">What a message names.</param>
[Experimental("DRDATA001")]
internal sealed record CollectionProjection(
    ProjectionPlan Element,
    CollectionKind Kind,
    Type ResultType,
    RowIdentity Identity,
    string Source
) : ProjectionPlan(Source)
{
    /// <summary>The collection navigation whose collection type is built; required for <see cref="CollectionKind.Navigation"/>.</summary>
    public RuntimeNavigation? Navigation { get; init; }

    /// <summary>
    /// The columns that tell one result from the next when the sequence is the query's whole result; null when it is a
    /// member of a <see cref="NewProjection"/>, which holds the result's identity.
    /// </summary>
    public RowIdentity? Result { get; init; }
}

/// <summary>Identity columns: their ordinals in the select list and the kind each is read as.</summary>
[Experimental("DRDATA001")]
internal sealed record RowIdentity
{
    /// <summary>An identity of at least one column, with one kind per column.</summary>
    /// <param name="ordinals">The columns' ordinals.</param>
    /// <param name="kinds">The scalar kind of each column, in the same order.</param>
    /// <exception cref="ArgumentException">The identity has no column, or not one kind per ordinal.</exception>
    public RowIdentity(int[] ordinals, ScalarKind[] kinds)
    {
        ArgumentNullException.ThrowIfNull(ordinals);
        ArgumentNullException.ThrowIfNull(kinds);
        if (ordinals.Length == 0 || ordinals.Length != kinds.Length)
            throw new ArgumentException("An identity has at least one column and one kind per column.", nameof(kinds));
        Ordinals = ordinals;
        Kinds = kinds;
    }

    /// <summary>The columns' ordinals.</summary>
    public int[] Ordinals { get; }

    /// <summary>The scalar kind of each column, in the same order.</summary>
    public ScalarKind[] Kinds { get; }
}
