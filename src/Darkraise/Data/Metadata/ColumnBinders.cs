using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>What a binder is made from: a property's accessors and how it is stored.</summary>
[Experimental("DRDATA001")]
internal readonly record struct BinderSource(
    string EntityName,
    string PropertyName,
    MethodInfo Getter,
    MethodInfo Setter,
    Type PropertyType,
    bool EnumAsString
);

/// <summary>
/// Makes the binder of a property. Every generic binder is reached through a <c>switch</c> on the kind or on the enum's
/// underlying type, so each instantiation is visible to the NativeAOT compiler.
/// </summary>
[Experimental("DRDATA001")]
internal static class ColumnBinders
{
    /// <summary>The binder of every supported form except a nullable enum; null for a nullable enum or an unsupported type.</summary>
    public static ColumnBinder<TEntity>? Create<TEntity>(in BinderSource source)
        where TEntity : class
    {
        if (!ScalarTypes.TryClassify(source.PropertyType, out ScalarType scalar))
            return null;
        if (scalar.EnumType is { } enumType)
            return scalar.Nullable ? null : Enum<TEntity>(source, scalar.Kind, enumType);
        return scalar.Kind switch
        {
            ScalarKind.Boolean => Value<TEntity, bool>(source, scalar),
            ScalarKind.Int16 => Value<TEntity, short>(source, scalar),
            ScalarKind.Int32 => Value<TEntity, int>(source, scalar),
            ScalarKind.Int64 => Value<TEntity, long>(source, scalar),
            ScalarKind.Single => Value<TEntity, float>(source, scalar),
            ScalarKind.Double => Value<TEntity, double>(source, scalar),
            ScalarKind.Decimal => Value<TEntity, decimal>(source, scalar),
            ScalarKind.Guid => Value<TEntity, Guid>(source, scalar),
            ScalarKind.DateOnly => Value<TEntity, DateOnly>(source, scalar),
            ScalarKind.TimeOnly => Value<TEntity, TimeOnly>(source, scalar),
            ScalarKind.DateTime => Value<TEntity, DateTime>(source, scalar),
            ScalarKind.DateTimeOffset => Value<TEntity, DateTimeOffset>(source, scalar),
            ScalarKind.TimeSpan => Value<TEntity, TimeSpan>(source, scalar),
            ScalarKind.String => new ReferenceBinder<TEntity, string>(source, ScalarKind.String),
            ScalarKind.Bytes => new ReferenceBinder<TEntity, byte[]>(source, ScalarKind.Bytes),
            _ => null,
        };
    }

    /// <summary>The binder of every supported form, <typeparamref name="TProperty"/> being the property's type.</summary>
    /// <exception cref="ArgumentException"><typeparamref name="TProperty"/> is not the property's type.</exception>
    /// <exception cref="NotSupportedException">The property's type is not a supported scalar type.</exception>
    public static ColumnBinder<TEntity> CreateNamed<TEntity, TProperty>(in BinderSource source)
        where TEntity : class
    {
        if (source.PropertyType != typeof(TProperty))
            throw new ArgumentException(
                $"{source.EntityName}.{source.PropertyName} is of type {source.PropertyType.Name}, not {typeof(TProperty).Name}.",
                nameof(source)
            );
        if (!ScalarTypes.TryClassify(typeof(TProperty), out ScalarType scalar))
            throw new NotSupportedException(
                $"{source.EntityName}.{source.PropertyName}: the type {typeof(TProperty).Name} is not a supported column type."
            );
        if (scalar is not { Nullable: true, EnumType: { } enumType })
            return Create<TEntity>(source)!;
        return Type.GetTypeCode(enumType.GetEnumUnderlyingType()) switch
        {
            TypeCode.Byte => NullableEnum<TEntity, TProperty, byte>(source, scalar.Kind, enumType),
            TypeCode.SByte => NullableEnum<TEntity, TProperty, sbyte>(source, scalar.Kind, enumType),
            TypeCode.Int16 => NullableEnum<TEntity, TProperty, short>(source, scalar.Kind, enumType),
            TypeCode.UInt16 => NullableEnum<TEntity, TProperty, ushort>(source, scalar.Kind, enumType),
            TypeCode.Int32 => NullableEnum<TEntity, TProperty, int>(source, scalar.Kind, enumType),
            TypeCode.UInt32 => NullableEnum<TEntity, TProperty, uint>(source, scalar.Kind, enumType),
            _ => NullableEnum<TEntity, TProperty, long>(source, scalar.Kind, enumType),
        };
    }

    private static ColumnBinder<TEntity> Value<TEntity, T>(in BinderSource source, ScalarType scalar)
        where TEntity : class
        where T : struct =>
        scalar.Nullable
            ? new NullableValueBinder<TEntity, T>(source, scalar.Kind)
            : new ValueBinder<TEntity, T>(source, scalar.Kind);

    private static ColumnBinder<TEntity> Enum<TEntity>(in BinderSource source, ScalarKind kind, Type enumType)
        where TEntity : class =>
        Type.GetTypeCode(enumType.GetEnumUnderlyingType()) switch
        {
            TypeCode.Byte => Enum<TEntity, byte>(source, kind, enumType),
            TypeCode.SByte => Enum<TEntity, sbyte>(source, kind, enumType),
            TypeCode.Int16 => Enum<TEntity, short>(source, kind, enumType),
            TypeCode.UInt16 => Enum<TEntity, ushort>(source, kind, enumType),
            TypeCode.Int32 => Enum<TEntity, int>(source, kind, enumType),
            TypeCode.UInt32 => Enum<TEntity, uint>(source, kind, enumType),
            _ => Enum<TEntity, long>(source, kind, enumType),
        };

    private static ColumnBinder<TEntity> Enum<TEntity, TUnderlying>(in BinderSource source, ScalarKind kind, Type enumType)
        where TEntity : class
        where TUnderlying : struct, IBinaryInteger<TUnderlying>, IMinMaxValue<TUnderlying> =>
        source.EnumAsString
            ? new EnumTextBinder<TEntity, TUnderlying>(source, enumType)
            : new EnumBinder<TEntity, TUnderlying>(source, kind, enumType);

    private static ColumnBinder<TEntity> NullableEnum<TEntity, TProperty, TUnderlying>(
        in BinderSource source,
        ScalarKind kind,
        Type enumType
    )
        where TEntity : class
        where TUnderlying : struct, IBinaryInteger<TUnderlying>, IMinMaxValue<TUnderlying> =>
        source.EnumAsString
            ? new NamedNullableEnumTextBinder<TEntity, TProperty, TUnderlying>(source, enumType)
            : new NamedNullableEnumBinder<TEntity, TProperty, TUnderlying>(source, kind, enumType);
}
