using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations.Schema;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.Query;

/// <summary>
/// The ad hoc row types <c>SqlQuery&lt;T&gt;</c> reads: a type in no model, built by its public parameterless constructor
/// and its public settable properties, each read from the column its name or <c>[Column]</c> gives, an enum as its number.
/// One per built model; a type is kept only once it has been built.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class RowTypes
{
    private readonly ConcurrentDictionary<Type, RowType> types = new();

    /// <summary>How many row types are kept.</summary>
    public int Count => types.Count;

    /// <summary>The projection that builds a <typeparamref name="T"/>, its columns read from <paramref name="firstOrdinal"/> on.</summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="firstOrdinal">The ordinal of the first property's column.</param>
    /// <returns>A constructor with no argument and one scalar binding per property, in property order.</returns>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="T"/> is a value type that is not a scalar, has no public parameterless constructor, or has a
    /// property of an unsupported type.
    /// </exception>
    public NewProjection For<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            T
    >(int firstOrdinal)
    {
        // A factory that throws adds nothing, so a refused type is built again on the next call.
        RowType row = types.GetOrAdd(typeof(T), static _ => Build<T>());
        var bindings = new (PropertyInfo, ProjectionPlan)[row.Properties.Length];
        for (int i = 0; i < bindings.Length; i++)
        {
            (PropertyInfo property, ScalarKind kind) = row.Properties[i];
            bindings[i] = (property, new ScalarProjection(kind, firstOrdinal + i, property.PropertyType, row.Source));
        }
        return new NewProjection(row.Constructor, [], bindings, typeof(T), row.Source);
    }

    private static RowType Build<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            T
    >()
    {
        Type type = typeof(T);
        string name = QueryPrinter.TypeName(type);
        if (type.IsValueType)
            throw Refused(name, $"{name} is a value type that is not a scalar");
        ConstructorInfo constructor =
            (type.IsAbstract ? null : type.GetConstructor(Type.EmptyTypes))
            ?? throw Refused(name, $"{name} has no public parameterless constructor");

        List<(PropertyInfo, ScalarKind)> properties = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (
                property.GetIndexParameters().Length != 0
                || property.SetMethod is not { IsPublic: true }
                || Attribute.IsDefined(property, typeof(NotMappedAttribute), inherit: true)
                || !seen.Add(property.Name)
            )
            {
                continue;
            }
            if (!ScalarTypes.TryClassify(property.PropertyType, out ScalarType scalar))
            {
                throw Refused(
                    name,
                    $"the property {property.Name} has the unsupported type {QueryPrinter.TypeName(property.PropertyType)}"
                );
            }
            properties.Add((property, scalar.Kind));
        }
        if (properties.Count == 0)
            throw Refused(name, $"{name} has no public settable property");
        return new RowType(constructor, [.. properties], "SqlQuery<" + name + ">");
    }

    private static InvalidOperationException Refused(string name, string reason) =>
        new(
            $"SqlQuery<{name}>: {reason}. Register the type with modelBuilder.Entity<{name}>().HasNoKey().ToView(null), "
                + "or give it a public parameterless constructor and settable properties."
        );

    private sealed record RowType(
        ConstructorInfo Constructor,
        (PropertyInfo Property, ScalarKind Kind)[] Properties,
        string Source
    );
}
