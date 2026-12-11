using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata.Builders;

/// <summary>The facets a <see cref="PropertyBuilder{TProperty}"/> configures; null is a facet left to annotations and conventions.</summary>
[Experimental("DRDATA001")]
internal sealed class PropertyConfiguration(string name)
{
    /// <summary>The property's name.</summary>
    public string Name { get; } = name;

    public string? Column { get; set; }

    /// <summary>The store type, kept verbatim.</summary>
    public string? StoreType { get; set; }

    public bool? Required { get; set; }

    public int? MaxLength { get; set; }

    public string? DefaultValueSql { get; set; }

    /// <summary>The column's own collation, set by <c>UseCollation</c>; it wins over the model's.</summary>
    public string? Collation { get; set; }

    /// <summary>The provider type of <c>HasConversion</c>; only <see cref="string"/> on an enum property builds.</summary>
    public Type? Conversion { get; set; }

    public ValueGeneration? Generated { get; set; }

    /// <summary>Whether <c>IsConcurrencyToken</c> marked the property; null leaves it to <c>[ConcurrencyCheck]</c>.</summary>
    public bool? ConcurrencyToken { get; set; }

    /// <summary>Whether <c>IsRowVersion</c> marked the property.</summary>
    public bool RowVersion { get; set; }

    /// <summary>The type <c>Property&lt;TProperty&gt;(string)</c> declared: the type of a shadow property.</summary>
    public Type? DeclaredType { get; set; }

    /// <summary>
    /// A <c>Func&lt;BinderSource, ColumnBinder&lt;TEntity&gt;&gt;</c> over <see cref="ColumnBinders.CreateNamed{TEntity, TProperty}"/>,
    /// set by every <c>Property</c> call: it reaches the binder of a nullable enum through the builder's own type argument.
    /// </summary>
    public Delegate? NamedBinder { get; set; }
}
