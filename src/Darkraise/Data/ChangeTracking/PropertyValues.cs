using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>
/// The values of an entity's mapped scalar properties, shadow properties included: an entry's current or original values,
/// or a detached copy such as <see cref="Clone"/> returns.
/// </summary>
[Experimental("DRDATA001")]
public abstract class PropertyValues
{
    private protected PropertyValues(RuntimeEntityType type)
    {
        EntityType = type;
        Properties = [.. type.Properties.Select(property => property.Name)];
    }

    /// <summary>The names of the entity type's mapped scalar properties in model order: key, shadow and row version included.</summary>
    public IReadOnlyList<string> Properties { get; }

    private protected RuntimeEntityType EntityType { get; }

    /// <summary>The value of the property named <paramref name="propertyName"/>, boxed as <c>PropertyEntry</c> boxes it.</summary>
    /// <param name="propertyName">The property's name.</param>
    /// <exception cref="InvalidOperationException">The entity type has no property of that name.</exception>
    /// <exception cref="ArgumentException">The value set is not of the property's type, or is null for a property that cannot hold it.</exception>
    public object? this[string propertyName]
    {
        get => Read(IndexOf(propertyName));
        set
        {
            int property = IndexOf(propertyName);
            Validate(property, value);
            Write(property, value);
        }
    }

    /// <summary>The value of the property named <paramref name="propertyName"/> as a <typeparamref name="TValue"/>.</summary>
    /// <typeparam name="TValue">The property's type.</typeparam>
    /// <param name="propertyName">The property's name.</param>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException">The entity type has no property of that name.</exception>
    /// <exception cref="InvalidCastException">The value is not a <typeparamref name="TValue"/>.</exception>
    public TValue GetValue<TValue>(string propertyName)
    {
        int property = IndexOf(propertyName);
        object? value = Read(property);
        return TryCast(value, out TValue cast)
            ? cast
            : throw new InvalidCastException(
                $"{EntityType.DisplayName}.{EntityType.Properties[property].Name} holds "
                    + $"{value?.GetType().Name ?? "null"}, not {typeof(TValue).Name}."
            );
    }

    /// <summary>Reads the value of the property named <paramref name="propertyName"/> as a <typeparamref name="TValue"/>.</summary>
    /// <typeparam name="TValue">The property's type.</typeparam>
    /// <param name="propertyName">The property's name.</param>
    /// <param name="value">The value, or the default of <typeparamref name="TValue"/> when false is returned.</param>
    /// <returns>False when the entity type has no property of that name or its value is not a <typeparamref name="TValue"/>.</returns>
    public bool TryGetValue<TValue>(string propertyName, out TValue value)
    {
        ArgumentNullException.ThrowIfNull(propertyName);
        int property = Find(propertyName);
        if (property >= 0 && TryCast(Read(property), out value))
            return true;
        value = default!;
        return false;
    }

    /// <summary>Sets every property from <paramref name="obj"/>, an instance of the entity type; shadow values are left as they are.</summary>
    /// <param name="obj">An instance of the entity type, tracked or not.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="obj"/> is not an instance of the entity type; nothing is set.
    /// </exception>
    public void SetValues(object obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        if (!EntityType.IsInstance(obj))
            throw OtherType(obj.GetType().Name, nameof(obj));
        EntityReader reader = new(obj);
        EntityType.Accept(reader);
        List<(int Property, object? Value)> values = [];
        foreach (RuntimeProperty property in EntityType.Properties)
            if (!property.IsShadow)
                values.Add((property.Index, ScalarBoxing.Box(reader.Values![property.Index], property.ClrType)));
        Apply(values);
    }

    /// <summary>Sets every property from <paramref name="propertyValues"/>, values of the same entity type.</summary>
    /// <param name="propertyValues">The values to copy.</param>
    /// <exception cref="ArgumentException">The values are of another entity type; nothing is set.</exception>
    public void SetValues(PropertyValues propertyValues)
    {
        ArgumentNullException.ThrowIfNull(propertyValues);
        if (propertyValues.EntityType != EntityType)
            throw OtherType(propertyValues.EntityType.DisplayName, nameof(propertyValues));
        List<(int Property, object? Value)> values = [];
        for (int i = 0; i < EntityType.Properties.Count; i++)
            values.Add((i, propertyValues.Read(i)));
        Apply(values);
    }

    /// <summary>Sets the properties <paramref name="values"/> names; a key naming no property is ignored.</summary>
    /// <typeparam name="TProperty">The dictionary's value type.</typeparam>
    /// <param name="values">Values by property name.</param>
    /// <exception cref="ArgumentException">A value is not of its property's type; nothing is set.</exception>
    public void SetValues<TProperty>(IDictionary<string, TProperty> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        List<(int Property, object? Value)> named = [];
        foreach (KeyValuePair<string, TProperty> pair in values)
        {
            int property = pair.Key is null ? -1 : Find(pair.Key);
            if (property >= 0)
                named.Add((property, pair.Value));
        }
        Apply(named);
    }

    /// <summary>A new, untracked instance of the entity type holding the values of its CLR properties; navigations are unset.</summary>
    /// <returns>The new entity.</returns>
    public object ToObject()
    {
        object?[] values = new object?[EntityType.Properties.Count];
        for (int i = 0; i < values.Length; i++)
            values[i] = Read(i);
        EntityWriter writer = new(values);
        EntityType.Accept(writer);
        return writer.Created!;
    }

    /// <summary>A detached copy of the values, which later changes to either do not reach.</summary>
    /// <returns>The copy.</returns>
    public PropertyValues Clone()
    {
        object?[] values = new object?[EntityType.Properties.Count];
        for (int i = 0; i < values.Length; i++)
        {
            object? value = Read(i);
            values[i] = value is byte[] bytes ? bytes.ToArray() : value;
        }
        return new ArrayPropertyValues(EntityType, values);
    }

    /// <summary>The value of property <paramref name="property"/>, boxed as <c>PropertyEntry</c> boxes it.</summary>
    private protected abstract object? Read(int property);

    /// <summary>Sets property <paramref name="property"/> to a value <see cref="Validate"/> accepted.</summary>
    private protected abstract void Write(int property, object? value);

    /// <summary>Throws the exception writing <paramref name="value"/> would, changing nothing.</summary>
    /// <exception cref="ArgumentException">The value is not of the property's type.</exception>
    private protected abstract void Validate(int property, object? value);

    // Checks every value before it writes any, so a refused call changes nothing.
    private void Apply(List<(int Property, object? Value)> values)
    {
        foreach ((int property, object? value) in values)
            Validate(property, value);
        foreach ((int property, object? value) in values)
            Write(property, value);
    }

    private int IndexOf(string propertyName)
    {
        ArgumentNullException.ThrowIfNull(propertyName);
        int property = Find(propertyName);
        return property >= 0
            ? property
            : throw new InvalidOperationException($"The entity type {EntityType.DisplayName} has no property {propertyName}.");
    }

    private int Find(string propertyName)
    {
        for (int i = 0; i < Properties.Count; i++)
            if (string.Equals(Properties[i], propertyName, StringComparison.Ordinal))
                return i;
        return -1;
    }

    private ArgumentException OtherType(string other, string parameter) =>
        new($"The values are of {other}, not {EntityType.DisplayName}.", parameter);

    private static bool TryCast<TValue>(object? value, out TValue cast)
    {
        if (value is TValue typed)
        {
            cast = typed;
            return true;
        }
        cast = default!;
        // A null reads as any type that holds null: a reference type or a Nullable<T>.
        return value is null && default(TValue) is null;
    }

    private sealed class EntityReader(object entity) : IEntityTypeVisitor
    {
        public ScalarValue[]? Values { get; private set; }

        public void Visit<
            [DynamicallyAccessedMembers(
                DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
            )]
                TEntity
        >(RuntimeEntityType<TEntity> type)
            where TEntity : class => Values = type.Snapshot((TEntity)entity);
    }

    private sealed class EntityWriter(object?[] values) : IEntityTypeVisitor
    {
        public object? Created { get; private set; }

        public void Visit<
            [DynamicallyAccessedMembers(
                DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
            )]
                TEntity
        >(RuntimeEntityType<TEntity> type)
            where TEntity : class
        {
            TEntity entity = type.Create();
            for (int i = 0; i < values.Length; i++)
                if (!type.Properties[i].IsShadow)
                    type.Binders[i].Set(entity, ScalarBoxing.ToScalar(values[i], type.Properties[i], type));
            Created = entity;
        }
    }
}
