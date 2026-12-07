using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata;

/// <summary>A relationship of a built model: the dependent's properties that hold the principal's key.</summary>
[Experimental("DRDATA001")]
internal sealed class RuntimeForeignKey(
    RuntimeEntityType dependent,
    RuntimeEntityType principal,
    IReadOnlyList<RuntimeProperty> properties,
    RuntimeKey principalKey,
    bool isRequired,
    bool isUnique,
    DeleteBehavior deleteBehavior,
    string constraintName,
    string origin
)
{
    public RuntimeEntityType Dependent { get; } = dependent;

    public RuntimeEntityType Principal { get; } = principal;

    /// <summary>The dependent's foreign-key properties, in the order of the principal key's properties.</summary>
    public IReadOnlyList<RuntimeProperty> Properties { get; } = properties;

    public RuntimeKey PrincipalKey { get; } = principalKey;

    public bool IsRequired { get; } = isRequired;

    /// <summary>Whether at most one dependent refers to a principal: a one-to-one relationship.</summary>
    public bool IsUnique { get; } = isUnique;

    public DeleteBehavior DeleteBehavior { get; } = deleteBehavior;

    public string ConstraintName { get; } = constraintName;

    /// <summary>The convention step or annotation that chose the foreign key, for the model's dump.</summary>
    public string Origin { get; } = origin;

    /// <summary>The dependent's navigation to the principal; null when the dependent has none.</summary>
    public RuntimeNavigation? DependentToPrincipal { get; internal set; }

    /// <summary>The principal's navigation to its dependents; null when the principal has none.</summary>
    public RuntimeNavigation? PrincipalToDependent { get; internal set; }
}

/// <summary>A reference or collection navigation of a built model.</summary>
[Experimental("DRDATA001")]
internal sealed class RuntimeNavigation(
    string name,
    RuntimeEntityType declaringType,
    RuntimeEntityType targetType,
    NavigationAccessor accessor
)
{
    public string Name { get; } = name;

    public RuntimeEntityType DeclaringType { get; } = declaringType;

    public RuntimeEntityType TargetType { get; } = targetType;

    public bool IsCollection => Accessor is CollectionAccessor;

    /// <summary>The relationship the navigation crosses; null until the model's relationships are built.</summary>
    public RuntimeForeignKey? ForeignKey { get; internal set; }

    /// <summary>The navigation of the other side of the relationship; null when that side has none.</summary>
    public RuntimeNavigation? Inverse { get; internal set; }

    public NavigationAccessor Accessor { get; } = accessor;
}

/// <summary>A many-to-many navigation of a built model, crossing a join entity type.</summary>
[Experimental("DRDATA001")]
internal sealed class RuntimeSkipNavigation(
    string name,
    RuntimeEntityType declaringType,
    RuntimeEntityType targetType,
    RuntimeEntityType joinType,
    RuntimeForeignKey foreignKey,
    RuntimeForeignKey inverseForeignKey,
    CollectionAccessor accessor
)
{
    public string Name { get; } = name;

    public RuntimeEntityType DeclaringType { get; } = declaringType;

    public RuntimeEntityType TargetType { get; } = targetType;

    public RuntimeEntityType JoinType { get; } = joinType;

    /// <summary>The join type's foreign key to <see cref="DeclaringType"/>.</summary>
    public RuntimeForeignKey ForeignKey { get; } = foreignKey;

    /// <summary>The join type's foreign key to <see cref="TargetType"/>.</summary>
    public RuntimeForeignKey InverseForeignKey { get; } = inverseForeignKey;

    /// <summary>The skip navigation of the other side; null when that side has none.</summary>
    public RuntimeSkipNavigation? Inverse { get; internal set; }

    public CollectionAccessor Accessor { get; } = accessor;
}
