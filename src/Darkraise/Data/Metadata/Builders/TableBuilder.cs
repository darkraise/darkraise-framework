using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata.Builders;

/// <summary>Configures the table of an entity type, given by <c>ToTable</c>.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
public sealed class TableBuilder<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity
>
    where TEntity : class
{
    private readonly EntityConfiguration<TEntity> configuration;

    internal TableBuilder(EntityConfiguration<TEntity> configuration) => this.configuration = configuration;

    /// <summary>
    /// Declares that the table has a trigger, which <c>EnsureCreatedAsync</c> does not create. SQL Server returns no
    /// generated values from a statement on such a table, so a save reads them back after the triggers ran; the other
    /// databases save alike with and without the declaration.
    /// </summary>
    /// <param name="name">The trigger's name.</param>
    /// <returns>This builder.</returns>
    public TableBuilder<TEntity> HasTrigger(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        configuration.Triggers.Add(name);
        return this;
    }
}
