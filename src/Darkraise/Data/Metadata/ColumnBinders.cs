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

    /// <summary>The binder of a <see langword="uint"/> property that is the row version, written and read as Int64.</summary>
    /// <exception cref="ArgumentException">The property's type is not <see langword="uint"/>.</exception>
    public static ColumnBinder<TEntity> RowVersion<TEntity>(in BinderSource source)
        where TEntity : class
    {
        if (source.PropertyType != typeof(uint))
            throw new ArgumentException(
                $"{source.EntityName}.{source.PropertyName} is of type {source.PropertyType.Name}, not UInt32.",
                nameof(source)
            );
        return new RowVersionBinder<TEntity>(source);
    }

    /// <summary>The binder of a shadow property, over the entity's shadow values.</summary>
    public static ShadowBinder<TEntity> Shadow<TEntity>(string entityName, RuntimeProperty property)
        where TEntity : class => new(entityName, property);

    /// <summary>The binder of a property of an implicit join type, over the row's values.</summary>
    /// <param name="entityName">The join type's name.</param>
    /// <param name="property">The property.</param>
    /// <param name="count">The join type's property count: the length of a row's values.</param>
    public static JoinRowBinder JoinRow(string entityName, RuntimeProperty property, int count) =>
        new(entityName, property, count);

    /// <summary>The value of a property no value was given yet: the type's zero, or NULL for a kind with none.</summary>
    internal static ScalarValue Zero(ScalarKind kind) =>
        kind switch
        {
            ScalarKind.Boolean => ScalarValue.From(false),
            ScalarKind.Int16 => ScalarValue.From((short)0),
            ScalarKind.Int32 => ScalarValue.From(0),
            ScalarKind.Int64 => ScalarValue.From(0L),
            ScalarKind.Single => ScalarValue.From(0f),
            ScalarKind.Double => ScalarValue.From(0d),
            ScalarKind.Decimal => ScalarValue.From(0m),
            ScalarKind.Guid => ScalarValue.From(Guid.Empty),
            ScalarKind.DateOnly => ScalarValue.From(default(DateOnly)),
            ScalarKind.TimeOnly => ScalarValue.From(default(TimeOnly)),
            ScalarKind.DateTime => ScalarValue.From(default(DateTime)),
            ScalarKind.DateTimeOffset => ScalarValue.From(default(DateTimeOffset)),
            ScalarKind.TimeSpan => ScalarValue.From(default(TimeSpan)),
            _ => ScalarValue.Null(kind),
        };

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

/// <summary>
/// The binder of a row version: a <see langword="uint"/> property the provider stores in a column it reads as Int64.
/// A value outside <see langword="uint"/>'s range throws without the value.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class RowVersionBinder<TEntity>(in BinderSource source)
    : ColumnBinder<TEntity>(source.EntityName, source.PropertyName, ScalarKind.Int64, acceptsNull: false)
    where TEntity : class
{
    private readonly Func<TEntity, uint> get = source.Getter.CreateDelegate<Func<TEntity, uint>>();
    private readonly Action<TEntity, uint> set = source.Setter.CreateDelegate<Action<TEntity, uint>>();

    public override void Read(RowReader reader, int ordinal, TEntity entity) => set(entity, ReadVersion(reader, ordinal));

    public override void Write(TEntity entity, ParameterWriter writer) => writer.Add((long)get(entity));

    public override ScalarValue Snapshot(TEntity entity) => ScalarValue.From((long)get(entity));

    public override bool Matches(TEntity entity, in ScalarValue value) => Snapshot(entity).Equals(value);

    public override ScalarValue ReadValue(RowReader reader, int ordinal) => ScalarValue.From((long)ReadVersion(reader, ordinal));

    public override void Set(TEntity entity, in ScalarValue value)
    {
        if (value.IsNull)
            throw NullIntoNonNullable(typeof(uint));
        set(entity, ToVersion(value.AsInt64()));
    }

    /// <remarks>A row version is never part of a key (a model failure), so no key value converts.</remarks>
    public override bool TryConvertKey(object? value, out ScalarValue result)
    {
        result = default;
        return false;
    }

    private uint ReadVersion(RowReader reader, int ordinal)
    {
        if (reader.IsNull(ordinal))
            throw NullIntoNonNullable(typeof(uint));
        return ToVersion(reader.GetInt64(ordinal));
    }

    private uint ToVersion(long value) =>
        value is >= 0 and <= uint.MaxValue
            ? (uint)value
            : throw new InvalidOperationException(
                $"{EntityName}.{PropertyName}: the row version read is outside the range of uint."
            );
}

/// <summary>
/// The binder of a shadow property: it reads and writes the value at the property's <see cref="RuntimeProperty.ShadowIndex"/>
/// in an entity's shadow values. The members that take only the entity see the property at its default, as a caller with
/// no shadow values does.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
internal sealed class ShadowBinder<TEntity>(string entityName, RuntimeProperty property)
    : ColumnBinder<TEntity>(
        entityName,
        property.Name,
        property.Kind,
        acceptsNull: !property.ClrType.IsValueType || Nullable.GetUnderlyingType(property.ClrType) is not null
    )
    where TEntity : class
{
    public RuntimeProperty Property { get; } = property;

    /// <summary>
    /// The value of an entity that has no shadow values yet: NULL for a nullable property or a reference type, else the
    /// type's zero.
    /// </summary>
    public ScalarValue Default => Property.IsNullable || AcceptsNull ? ScalarValue.Null(Kind) : ColumnBinders.Zero(Kind);

    /// <summary>The property's value in <paramref name="shadow"/>; <see cref="Default"/> when it is null.</summary>
    public ScalarValue Get(ScalarValue[]? shadow) => shadow is null ? Default : shadow[Property.ShadowIndex];

    /// <summary>Sets the property's value in <paramref name="shadow"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="value"/> is not of the property's kind.</exception>
    public void Set(ScalarValue[] shadow, in ScalarValue value)
    {
        if (value.Kind != Kind)
            throw new ArgumentException($"{EntityName}.{PropertyName} holds {Kind} values, not {value.Kind}.", nameof(value));
        shadow[Property.ShadowIndex] = value;
    }

    /// <summary>Sets the property's value in <paramref name="shadow"/> from a column of the current row.</summary>
    public void Read(RowReader reader, int ordinal, ScalarValue[] shadow) =>
        shadow[Property.ShadowIndex] = ReadValue(reader, ordinal);

    /// <summary>Appends the property's value in <paramref name="shadow"/>, or <see cref="Default"/> when it is null.</summary>
    public void Write(ScalarValue[]? shadow, ParameterWriter writer) => Get(shadow).WriteTo(writer);

    /// <summary>The property's value in <paramref name="shadow"/>, a byte array copied.</summary>
    public ScalarValue Snapshot(ScalarValue[]? shadow)
    {
        ScalarValue value = Get(shadow);
        return value.Kind == ScalarKind.Bytes && !value.IsNull ? ScalarValue.From((byte[])value.AsBytes().Clone()) : value;
    }

    /// <summary>Whether the property's value in <paramref name="shadow"/> equals <paramref name="value"/>.</summary>
    public bool Matches(ScalarValue[]? shadow, in ScalarValue value) => Get(shadow).Equals(value);

    /// <remarks>The entity holds no shadow value, so the column's value is not kept.</remarks>
    public override void Read(RowReader reader, int ordinal, TEntity entity) { }

    public override void Write(TEntity entity, ParameterWriter writer) => Default.WriteTo(writer);

    public override ScalarValue Snapshot(TEntity entity) => Default;

    public override bool Matches(TEntity entity, in ScalarValue value) => Default.Equals(value);

    public override ScalarValue ReadValue(RowReader reader, int ordinal) =>
        reader.IsNull(ordinal) ? ScalarValue.Null(Kind) : ScalarValue.Read(reader, ordinal, Kind);

    /// <remarks>The entity holds no shadow value, so the value is not kept.</remarks>
    public override void Set(TEntity entity, in ScalarValue value) { }

    /// <remarks>A shadow property is never in an application type's key (a model failure), so no key value converts.</remarks>
    public override bool TryConvertKey(object? value, out ScalarValue result)
    {
        result = default;
        return false;
    }
}

/// <summary>
/// The binder of a property of an implicit join type: it reads and writes the <see cref="JoinRow"/>'s own values at the
/// property's index, since a join row has no CLR property to bind.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class JoinRowBinder(string entityName, RuntimeProperty property, int count)
    : ColumnBinder<JoinRow>(entityName, property.Name, property.Kind, property.IsNullable)
{
    private readonly int index = property.Index;

    /// <summary>The value of a row no value was given yet.</summary>
    public ScalarValue Default => AcceptsNull ? ScalarValue.Null(Kind) : ColumnBinders.Zero(Kind);

    public override void Read(RowReader reader, int ordinal, JoinRow entity)
    {
        ScalarValue value = ReadValue(reader, ordinal);
        if (value.IsNull && !AcceptsNull)
            throw NullIntoNonNullable(property.ClrType);
        entity.ValuesFor(count)[index] = value;
    }

    public override void Write(JoinRow entity, ParameterWriter writer) => Get(entity).WriteTo(writer);

    public override ScalarValue Snapshot(JoinRow entity)
    {
        ScalarValue value = Get(entity);
        return value.Kind == ScalarKind.Bytes && !value.IsNull ? ScalarValue.From((byte[])value.AsBytes().Clone()) : value;
    }

    public override bool Matches(JoinRow entity, in ScalarValue value) => Get(entity).Equals(value);

    public override ScalarValue ReadValue(RowReader reader, int ordinal) =>
        reader.IsNull(ordinal) ? ScalarValue.Null(Kind) : ScalarValue.Read(reader, ordinal, Kind);

    /// <exception cref="ArgumentException"><paramref name="value"/> is not of the property's kind.</exception>
    public override void Set(JoinRow entity, in ScalarValue value)
    {
        if (value.Kind != Kind)
            throw new ArgumentException($"{EntityName}.{PropertyName} holds {Kind} values, not {value.Kind}.", nameof(value));
        if (value.IsNull && !AcceptsNull)
            throw NullIntoNonNullable(property.ClrType);
        entity.ValuesFor(count)[index] = value;
    }

    /// <remarks>A join type has no application type, so no caller finds a join row by a key value.</remarks>
    public override bool TryConvertKey(object? value, out ScalarValue result)
    {
        result = default;
        return false;
    }

    // A value not set yet beside one that was has no kind of its own.
    private ScalarValue Get(JoinRow entity) =>
        entity.Values.Length == 0 || entity.Values[index].Kind != Kind ? Default : entity.Values[index];
}
