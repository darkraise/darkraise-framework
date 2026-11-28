using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Darkraise.Data.AotSpike;

public abstract class ColumnBinder<TEntity>
    where TEntity : class
{
    protected ColumnBinder(PropertyInfo property, int ordinal)
    {
        Property = property;
        Ordinal = ordinal;
    }

    public PropertyInfo Property { get; }

    public int Ordinal { get; }

    public abstract void Read(RowReader reader, TEntity entity);

    public abstract bool ValueEquals(TEntity left, TEntity right);

    public abstract void Copy(TEntity source, TEntity target);
}

/// <summary>One typed getter and setter delegate per property, created once through reflection.</summary>
public abstract class ColumnBinder<TEntity, TProperty> : ColumnBinder<TEntity>
    where TEntity : class
{
    protected readonly Func<TEntity, TProperty> Getter;
    protected readonly Action<TEntity, TProperty> Setter;

    protected ColumnBinder(PropertyInfo property, int ordinal)
        : base(property, ordinal)
    {
        // A projected type reaches the module only through the expression tree, which keeps the setter alone.
        Getter = property.GetMethod?.CreateDelegate<Func<TEntity, TProperty>>()!;
        Setter = property.SetMethod!.CreateDelegate<Action<TEntity, TProperty>>();
    }

    public sealed override bool ValueEquals(TEntity left, TEntity right) =>
        EqualityComparer<TProperty>.Default.Equals(Getter(left), Getter(right));

    public sealed override void Copy(TEntity source, TEntity target) => Setter(target, Getter(source));
}

public sealed class Int32Binder<TEntity>(PropertyInfo property, int ordinal) : ColumnBinder<TEntity, int>(property, ordinal)
    where TEntity : class
{
    public override void Read(RowReader reader, TEntity entity) => Setter(entity, reader.GetInt32(Ordinal));
}

public sealed class NullableInt32Binder<TEntity>(PropertyInfo property, int ordinal)
    : ColumnBinder<TEntity, int?>(property, ordinal)
    where TEntity : class
{
    public override void Read(RowReader reader, TEntity entity) =>
        Setter(entity, reader.IsNull(Ordinal) ? (int?)null : reader.GetInt32(Ordinal));
}

public sealed class Int64Binder<TEntity>(PropertyInfo property, int ordinal) : ColumnBinder<TEntity, long>(property, ordinal)
    where TEntity : class
{
    public override void Read(RowReader reader, TEntity entity) => Setter(entity, reader.GetInt64(Ordinal));
}

public sealed class StringBinder<TEntity>(PropertyInfo property, int ordinal) : ColumnBinder<TEntity, string?>(property, ordinal)
    where TEntity : class
{
    public override void Read(RowReader reader, TEntity entity) =>
        Setter(entity, reader.IsNull(Ordinal) ? null : reader.GetString(Ordinal));
}

public sealed class DateTimeBinder<TEntity>(PropertyInfo property, int ordinal)
    : ColumnBinder<TEntity, DateTime>(property, ordinal)
    where TEntity : class
{
    public override void Read(RowReader reader, TEntity entity) => Setter(entity, reader.GetDateTime(Ordinal));
}

public sealed class DecimalBinder<TEntity>(PropertyInfo property, int ordinal) : ColumnBinder<TEntity, decimal>(property, ordinal)
    where TEntity : class
{
    public override void Read(RowReader reader, TEntity entity) => Setter(entity, reader.GetDecimal(Ordinal));
}

public sealed class BooleanBinder<TEntity>(PropertyInfo property, int ordinal) : ColumnBinder<TEntity, bool>(property, ordinal)
    where TEntity : class
{
    public override void Read(RowReader reader, TEntity entity) => Setter(entity, reader.GetBoolean(Ordinal));
}

public sealed class GuidBinder<TEntity>(PropertyInfo property, int ordinal) : ColumnBinder<TEntity, Guid>(property, ordinal)
    where TEntity : class
{
    public override void Read(RowReader reader, TEntity entity) => Setter(entity, reader.GetGuid(Ordinal));
}

public sealed class DoubleBinder<TEntity>(PropertyInfo property, int ordinal) : ColumnBinder<TEntity, double>(property, ordinal)
    where TEntity : class
{
    public override void Read(RowReader reader, TEntity entity) => Setter(entity, reader.GetDouble(Ordinal));
}

/// <summary>An enum the application registered: typed delegates over the enum type, no boxing.</summary>
public sealed class EnumBinder<TEntity, TEnum>(PropertyInfo property, int ordinal) : ColumnBinder<TEntity, TEnum>(property, ordinal)
    where TEntity : class
    where TEnum : struct, Enum
{
    public override void Read(RowReader reader, TEntity entity) =>
        Setter(entity, Unsafe.BitCast<int, TEnum>(reader.GetInt32(Ordinal)));
}

/// <summary>An enum nobody registered, bound through delegates over its underlying type (a probe: the runtime may refuse).</summary>
public sealed class UnderlyingInt32EnumBinder<TEntity>(PropertyInfo property, int ordinal) : ColumnBinder<TEntity, int>(property, ordinal)
    where TEntity : class
{
    public override void Read(RowReader reader, TEntity entity) => Setter(entity, reader.GetInt32(Ordinal));
}

/// <summary>An enum nobody registered: plain reflection with boxing.</summary>
public sealed class BoxedEnumBinder<TEntity>(PropertyInfo property, int ordinal) : ColumnBinder<TEntity>(property, ordinal)
    where TEntity : class
{
    public override void Read(RowReader reader, TEntity entity) =>
        Property.SetValue(entity, Enum.ToObject(Property.PropertyType, reader.GetInt32(Ordinal)));

    public override bool ValueEquals(TEntity left, TEntity right) => Equals(Property.GetValue(left), Property.GetValue(right));

    public override void Copy(TEntity source, TEntity target) => Property.SetValue(target, Property.GetValue(source));
}

public abstract class EnumBinderFactory
{
    public abstract ColumnBinder<TEntity> Create<TEntity>(PropertyInfo property, int ordinal)
        where TEntity : class;
}

public sealed class EnumBinderFactory<TEnum> : EnumBinderFactory
    where TEnum : struct, Enum
{
    public override ColumnBinder<TEntity> Create<TEntity>(PropertyInfo property, int ordinal) =>
        new EnumBinder<TEntity, TEnum>(property, ordinal);
}

public sealed class EnumRegistry
{
    private readonly Dictionary<Type, EnumBinderFactory> _factories = [];

    public bool UseUnderlyingType { get; init; }

    public EnumRegistry Register<TEnum>()
        where TEnum : struct, Enum
    {
        _factories[typeof(TEnum)] = new EnumBinderFactory<TEnum>();
        return this;
    }

    public bool TryGet(Type enumType, [NotNullWhen(true)] out EnumBinderFactory? factory) =>
        _factories.TryGetValue(enumType, out factory);
}

public sealed class EntityShape<TEntity>(Func<TEntity> factory, ColumnBinder<TEntity>[] binders)
    where TEntity : class
{
    public ColumnBinder<TEntity>[] Binders { get; } = binders;

    public TEntity Materialize(RowReader reader)
    {
        var entity = factory();
        var all = Binders;
        for (var i = 0; i < all.Length; i++)
        {
            all[i].Read(reader, entity);
        }

        return entity;
    }

    public TEntity Snapshot(TEntity source)
    {
        var copy = factory();
        var all = Binders;
        for (var i = 0; i < all.Length; i++)
        {
            all[i].Copy(source, copy);
        }

        return copy;
    }

    public bool AllEqual(TEntity left, TEntity right)
    {
        var all = Binders;
        for (var i = 0; i < all.Length; i++)
        {
            if (!all[i].ValueEquals(left, right))
            {
                return false;
            }
        }

        return true;
    }
}

public static class EntityShapeBuilder
{
    public const DynamicallyAccessedMemberTypes EntityMembers =
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor;

    public static EntityShape<TEntity> Build<[DynamicallyAccessedMembers(EntityMembers)] TEntity>(EnumRegistry enums)
        where TEntity : class
    {
        var properties = typeof(TEntity).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var binders = new ColumnBinder<TEntity>[properties.Length];
        for (var i = 0; i < properties.Length; i++)
        {
            binders[i] = CreateBinder<TEntity>(properties[i], RowReader.OrdinalOf(properties[i].Name), enums);
        }

        return new EntityShape<TEntity>(Activator.CreateInstance<TEntity>, binders);
    }

    public static ColumnBinder<TEntity> CreateBinder<TEntity>(PropertyInfo property, int ordinal, EnumRegistry enums)
        where TEntity : class
    {
        var type = property.PropertyType;
        if (type == typeof(int))
        {
            return new Int32Binder<TEntity>(property, ordinal);
        }

        if (type == typeof(int?))
        {
            return new NullableInt32Binder<TEntity>(property, ordinal);
        }

        if (type == typeof(long))
        {
            return new Int64Binder<TEntity>(property, ordinal);
        }

        if (type == typeof(string))
        {
            return new StringBinder<TEntity>(property, ordinal);
        }

        if (type == typeof(DateTime))
        {
            return new DateTimeBinder<TEntity>(property, ordinal);
        }

        if (type == typeof(decimal))
        {
            return new DecimalBinder<TEntity>(property, ordinal);
        }

        if (type == typeof(bool))
        {
            return new BooleanBinder<TEntity>(property, ordinal);
        }

        if (type == typeof(Guid))
        {
            return new GuidBinder<TEntity>(property, ordinal);
        }

        if (type == typeof(double))
        {
            return new DoubleBinder<TEntity>(property, ordinal);
        }

        if (type.IsEnum)
        {
            if (enums.TryGet(type, out var factory))
            {
                return factory.Create<TEntity>(property, ordinal);
            }

            return enums.UseUnderlyingType && Enum.GetUnderlyingType(type) == typeof(int)
                ? new UnderlyingInt32EnumBinder<TEntity>(property, ordinal)
                : new BoxedEnumBinder<TEntity>(property, ordinal);
        }

        throw new NotSupportedException($"Property {property.DeclaringType?.Name}.{property.Name} has unsupported type {type}.");
    }
}

/// <summary>The comparison point: PropertyInfo.SetValue with boxed values on every row.</summary>
public sealed class ReflectionMaterializer<[DynamicallyAccessedMembers(EntityShapeBuilder.EntityMembers)] TEntity>
    where TEntity : class
{
    private readonly PropertyInfo[] _properties;
    private readonly int[] _ordinals;
    private readonly bool[] _isEnum;

    public ReflectionMaterializer()
    {
        _properties = typeof(TEntity).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        _ordinals = new int[_properties.Length];
        _isEnum = new bool[_properties.Length];
        for (var i = 0; i < _properties.Length; i++)
        {
            _ordinals[i] = RowReader.OrdinalOf(_properties[i].Name);
            _isEnum[i] = _properties[i].PropertyType.IsEnum;
        }
    }

    public TEntity Materialize(RowReader reader)
    {
        var entity = Activator.CreateInstance<TEntity>();
        for (var i = 0; i < _properties.Length; i++)
        {
            var value = reader.GetValue(_ordinals[i]);
            if (value is not null && _isEnum[i])
            {
                value = Enum.ToObject(_properties[i].PropertyType, value);
            }

            _properties[i].SetValue(entity, value);
        }

        return entity;
    }
}
