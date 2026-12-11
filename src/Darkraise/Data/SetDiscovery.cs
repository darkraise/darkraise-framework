using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Darkraise.Data;

/// <summary>Finds a model's entity types in the <c>DbSet</c> properties of the options' context type.</summary>
[Experimental("DRDATA001")]
internal static class SetDiscovery
{
    /// <summary>
    /// Reads each public <c>DbSet&lt;TEntity&gt;</c> property of <paramref name="optionsContextType"/> once on
    /// <paramref name="context"/> and registers its entity type under the property's name. A getter that returns null
    /// adds a failure; a getter that throws throws its own exception, unwrapped.
    /// </summary>
    /// <param name="context">The context whose first operation builds the model.</param>
    /// <param name="optionsContextType">The options' <c>TContext</c>; only its sets make the model.</param>
    /// <param name="modelBuilder">The builder the sets are registered on.</param>
    public static void Discover(
        DbContext context,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type optionsContextType,
        ModelBuilder modelBuilder
    )
    {
        foreach (PropertyInfo property in optionsContextType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            Type type = property.PropertyType;
            if (
                !type.IsConstructedGenericType
                || type.GetGenericTypeDefinition() != typeof(DbSet<>)
                || property.GetMethod is not { IsPublic: true }
                || property.GetIndexParameters().Length != 0
            )
            {
                continue;
            }

            // DoNotWrapExceptions: the getter's own exception reaches the caller, not a TargetInvocationException.
            if (property.GetValue(context, BindingFlags.DoNotWrapExceptions, null, null, null) is ISetRegistration set)
            {
                set.Register(modelBuilder, property.Name);
                continue;
            }

            string entity = type.GetGenericArguments()[0].Name;
            modelBuilder.Failures.Add(
                optionsContextType,
                property.Name,
                "the set property returned null, so its entity type cannot be found.",
                $"declare it as 'public DbSet<{entity}> {property.Name} => Set<{entity}>();', "
                    + $"or assign it in the constructor: '{property.Name} = Set<{entity}>();'."
            );
        }
    }
}

/// <summary>What a set does when discovery finds it: register its entity type under the property's name.</summary>
[Experimental("DRDATA001")]
internal interface ISetRegistration
{
    /// <summary>Registers the set's entity type on <paramref name="modelBuilder"/> under <paramref name="propertyName"/>.</summary>
    void Register(ModelBuilder modelBuilder, string propertyName);
}
