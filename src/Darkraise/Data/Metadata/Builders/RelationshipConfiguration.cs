using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata.Builders;

/// <summary>
/// What one <c>HasOne</c> or <c>HasMany</c> chain records, seen from the type whose builder started it; null is a facet
/// left to the conventions. Names are checked against the model when it is built.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class RelationshipConfiguration(Type declaringType, string? navigationName, bool isCollection, Type inverseType)
{
    /// <summary>The type whose builder called <c>HasOne</c> or <c>HasMany</c>.</summary>
    public Type DeclaringType { get; } = declaringType;

    /// <summary>The navigation the chain named on <see cref="DeclaringType"/>; null when it named none.</summary>
    public string? NavigationName { get; } = navigationName;

    /// <summary>Whether <c>HasMany</c> started the chain.</summary>
    public bool IsCollection { get; } = isCollection;

    /// <summary>The related type, which declares the inverse navigation.</summary>
    public Type InverseType { get; } = inverseType;

    /// <summary>The inverse navigation <c>WithOne</c> or <c>WithMany</c> named; null when it named none.</summary>
    public string? InverseName { get; set; }

    /// <summary>Whether the inverse side is a collection: true after <c>WithMany</c>, false after <c>WithOne</c>, null before either.</summary>
    public bool? Many { get; set; }

    /// <summary>The dependent's foreign-key property names in principal-key order; null when <c>HasForeignKey</c> was not called.</summary>
    public IReadOnlyList<string>? ForeignKeyNames { get; set; }

    /// <summary>The dependent of a one-to-one relationship, named by <c>HasForeignKey&lt;TDependent&gt;</c>.</summary>
    public Type? DependentType { get; set; }

    public bool? Required { get; set; }

    public DeleteBehavior? DeleteBehavior { get; set; }

    public string? ConstraintName { get; set; }

    /// <summary>The name <c>UsingEntity(string)</c> gave an implicit join entity type.</summary>
    public string? JoinEntityName { get; set; }

    /// <summary>The explicit join entity type of <c>UsingEntity&lt;TJoin&gt;</c>.</summary>
    public Type? JoinEntityType { get; set; }
}
