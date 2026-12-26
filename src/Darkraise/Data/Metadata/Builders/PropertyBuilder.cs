using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata.Builders;

/// <summary>Configures how a property maps to its column; a later call wins per facet.</summary>
/// <typeparam name="TProperty">The property's type.</typeparam>
[Experimental("DRDATA001")]
public sealed class PropertyBuilder<TProperty>
{
    private readonly PropertyConfiguration configuration;

    internal PropertyBuilder(PropertyConfiguration configuration) => this.configuration = configuration;

    /// <summary>Sets the column's name; the default is the property's name.</summary>
    /// <param name="name">The column's name.</param>
    /// <returns>This builder.</returns>
    public PropertyBuilder<TProperty> HasColumnName(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        configuration.Column = name;
        return this;
    }

    /// <summary>Sets the column's store type, kept verbatim; the default is the provider's type for the property.</summary>
    /// <param name="typeName">The store type, such as <c>varchar(200)</c>.</param>
    /// <returns>This builder.</returns>
    public PropertyBuilder<TProperty> HasColumnType(string typeName)
    {
        ArgumentException.ThrowIfNullOrEmpty(typeName);
        configuration.StoreType = typeName;
        return this;
    }

    /// <summary>Sets whether the column refuses NULL.</summary>
    /// <param name="required">Whether the column is <c>not null</c>.</param>
    /// <returns>This builder.</returns>
    public PropertyBuilder<TProperty> IsRequired(bool required = true)
    {
        configuration.Required = required;
        return this;
    }

    /// <summary>Sets the maximum length of a string, byte array or enum stored as a string.</summary>
    /// <param name="maxLength">The length.</param>
    /// <returns>This builder.</returns>
    public PropertyBuilder<TProperty> HasMaxLength(int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLength);
        configuration.MaxLength = maxLength;
        return this;
    }

    /// <summary>Sets the SQL expression of the column's default value.</summary>
    /// <param name="sql">The expression, such as <c>now()</c>.</param>
    /// <returns>This builder.</returns>
    public PropertyBuilder<TProperty> HasDefaultValueSql(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        configuration.DefaultValueSql = sql;
        return this;
    }

    /// <summary>
    /// Sets the collation of a string column, written after its type when the schema is created; it wins over the
    /// model's <see cref="ModelBuilder.UseCollation(string)"/>. Queries compare under the column's
    /// collation; on SQL Server, naming the collation of a <c>varchar</c> column also lets an equality with it use the
    /// column's index. On MySQL and SQL Server the name has only letters, digits and underscores.
    /// </summary>
    /// <param name="collation">The collation's name, such as <c>utf8mb4_0900_bin</c>.</param>
    /// <returns>This builder.</returns>
    public PropertyBuilder<TProperty> UseCollation(string collation)
    {
        ArgumentException.ThrowIfNullOrEmpty(collation);
        configuration.Collation = collation;
        return this;
    }

    /// <summary>Stores the property as <typeparamref name="TProvider"/>; only <see cref="string"/> on an enum property is supported.</summary>
    /// <typeparam name="TProvider">The stored type.</typeparam>
    /// <returns>This builder.</returns>
    public PropertyBuilder<TProperty> HasConversion<TProvider>()
    {
        configuration.Conversion = typeof(TProvider);
        return this;
    }

    /// <summary>The database never generates the value.</summary>
    /// <returns>This builder.</returns>
    public PropertyBuilder<TProperty> ValueGeneratedNever()
    {
        configuration.Generated = ValueGeneration.Never;
        return this;
    }

    /// <summary>The database generates the value when the row is inserted.</summary>
    /// <returns>This builder.</returns>
    public PropertyBuilder<TProperty> ValueGeneratedOnAdd()
    {
        configuration.Generated = ValueGeneration.OnAdd;
        return this;
    }

    /// <summary>The database generates the value when the row is inserted or updated.</summary>
    /// <returns>This builder.</returns>
    public PropertyBuilder<TProperty> ValueGeneratedOnAddOrUpdate()
    {
        configuration.Generated = ValueGeneration.OnAddOrUpdate;
        return this;
    }

    /// <summary>
    /// Sets whether the property is a concurrency token: a save that updates or deletes the row checks that the column
    /// still holds the value read, and fails with <see cref="DbUpdateConcurrencyException"/> when it does not. The
    /// application sets a token's new value itself.
    /// </summary>
    /// <param name="concurrencyToken">Whether the property is a token; false clears <c>[ConcurrencyCheck]</c>.</param>
    /// <returns>This builder.</returns>
    public PropertyBuilder<TProperty> IsConcurrencyToken(bool concurrencyToken = true)
    {
        configuration.ConcurrencyToken = concurrencyToken;
        return this;
    }

    /// <summary>
    /// Makes the property the row version: a concurrency token the database changes on every write and the save reads
    /// back. On PostgreSQL it is a <see langword="uint"/> mapped to the system column <c>xmin</c>.
    /// </summary>
    /// <returns>This builder.</returns>
    public PropertyBuilder<TProperty> IsRowVersion()
    {
        configuration.RowVersion = true;
        return this;
    }
}
