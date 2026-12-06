using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Darkraise.Data.Metadata;

/// <summary>
/// The column facets of a mapped property, a fluent setting beating its annotation beating the convention; the model build
/// and ad hoc row types both read them here.
/// </summary>
[Experimental("DRDATA001")]
internal static class ColumnRules
{
    /// <summary><paramref name="configured"/>, else <c>[Column].Name</c>, else the property's name.</summary>
    public static string ColumnName(PropertyInfo property, string? configured) =>
        configured ?? Annotation<ColumnAttribute>(property)?.Name ?? property.Name;

    /// <summary>
    /// <paramref name="configured"/>, else <c>[Column].TypeName</c>, else null: the caller maps the property's kind.
    /// </summary>
    public static string? ConfiguredStoreType(PropertyInfo property, string? configured) =>
        configured ?? Annotation<ColumnAttribute>(property)?.TypeName;

    /// <summary><paramref name="configured"/>, else a positive <c>[MaxLength]</c>, else null.</summary>
    public static int? MaxLength(PropertyInfo property, int? configured) =>
        configured ?? (Annotation<MaxLengthAttribute>(property) is { Length: > 0 } annotated ? annotated.Length : null);

    private static TAttribute? Annotation<TAttribute>(PropertyInfo property)
        where TAttribute : Attribute => (TAttribute?)Attribute.GetCustomAttribute(property, typeof(TAttribute), inherit: true);
}
