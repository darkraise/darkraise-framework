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
}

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
) : ProjectionPlan(Source);
