using System.ComponentModel.DataAnnotations.Schema;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Darkraise.Data.Metadata;

/// <summary>What a scanned property's accessors make of it.</summary>
[Experimental("DRDATA001")]
internal enum PropertyShape
{
    /// <summary>A setter of any accessibility, <c>init</c> included.</summary>
    Settable,

    /// <summary>Get-only, the getter having a body: never mapped.</summary>
    Computed,

    /// <summary>Get-only, the getter compiler-generated: an auto-property the build refuses.</summary>
    GetOnlyAuto,

    /// <summary>Carries <see cref="NotMappedAttribute"/>.</summary>
    NotMapped,
}

/// <summary>One public instance property of an entity type, its accessors resolved on the type that declares them.</summary>
/// <param name="Name">The property's name.</param>
/// <param name="PropertyType">The property's type.</param>
/// <param name="DeclaringType">The most derived type declaring the property.</param>
/// <param name="Getter">The public getter.</param>
/// <param name="Setter">The setter of any accessibility, from the nearest base declaration for an override declaring only a getter.</param>
/// <param name="Shape">What the accessors make of the property.</param>
/// <param name="Nullability">The annotation's state, or null when nullability information is unavailable.</param>
/// <param name="Property">The most derived declaration.</param>
[Experimental("DRDATA001")]
internal sealed record ScannedProperty(
    string Name,
    Type PropertyType,
    Type DeclaringType,
    MethodInfo Getter,
    MethodInfo? Setter,
    PropertyShape Shape,
    NullabilityState? Nullability,
    PropertyInfo Property
);

/// <summary>Lists the properties of an entity type that are candidates for mapping.</summary>
[Experimental("DRDATA001")]
internal static class PropertyScanner
{
    private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance;

    /// <summary>
    /// Every public instance property with a public getter, declared or inherited, no indexer, one per name, in the order of
    /// <see cref="Type.GetProperties(BindingFlags)"/>.
    /// </summary>
    public static IReadOnlyList<ScannedProperty> Scan(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type entityType,
        NullabilityReader nullability
    )
    {
        ArgumentNullException.ThrowIfNull(entityType);
        ArgumentNullException.ThrowIfNull(nullability);

        List<ScannedProperty> scanned = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (PropertyInfo listed in entityType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (
                listed.GetIndexParameters().Length == 0
                && seen.Add(listed.Name)
                && Resolve(entityType, listed.Name, nullability) is { } property
            )
                scanned.Add(property);
        }
        return scanned;
    }

    // The walk goes through Type.BaseType from the entity type: a base class's private setter is invisible through the
    // derived type, and PropertyInfo.DeclaringType.GetProperty would raise IL2075.
    private static ScannedProperty? Resolve(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type entityType,
        string name,
        NullabilityReader nullability
    )
    {
        PropertyInfo? property = null;
        Type? declaringType = null;
        MethodInfo? getter = null;
        MethodInfo? setter = null;

        for (Type? type = entityType; type is not null; type = type.BaseType)
        {
            PropertyInfo? declared = DeclaredProperty(type, name);
            if (declared is null)
                continue;

            if (property is null)
            {
                property = declared;
                declaringType = type;
            }
            MethodInfo? declaredGetter = declared.GetGetMethod(nonPublic: true);
            MethodInfo? declaredSetter = declared.GetSetMethod(nonPublic: true);
            getter ??= declaredGetter;
            setter ??= declaredSetter;

            // Only an override takes a missing accessor from its base; a property hidden with new does not.
            if ((getter is not null && setter is not null) || !IsOverride(declaredGetter ?? declaredSetter!))
                break;
        }

        if (property is null || declaringType is null || getter is null || !getter.IsPublic)
            return null;

        // inherit: true reads the overridden declarations too, as the other annotations do.
        PropertyShape shape =
            Attribute.IsDefined(property, typeof(NotMappedAttribute), inherit: true) ? PropertyShape.NotMapped
            : setter is not null ? PropertyShape.Settable
            : getter.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) ? PropertyShape.GetOnlyAuto
            : PropertyShape.Computed;

        return new ScannedProperty(
            property.Name,
            property.PropertyType,
            declaringType,
            getter,
            setter,
            shape,
            nullability(property),
            property
        );
    }

    private static PropertyInfo? DeclaredProperty(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type,
        string name
    )
    {
        foreach (PropertyInfo declared in type.GetProperties(Declared))
        {
            if (declared.GetIndexParameters().Length == 0 && string.Equals(declared.Name, name, StringComparison.Ordinal))
                return declared;
        }
        return null;
    }

    private static bool IsOverride(MethodInfo accessor) =>
        accessor.IsVirtual && (accessor.Attributes & MethodAttributes.NewSlot) == 0;
}
