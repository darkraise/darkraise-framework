using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Providers;

namespace Darkraise.Data;

/// <summary>Builds the options of a context of type <typeparamref name="TContext"/>; select a provider with <c>UsePostgres</c>.</summary>
/// <typeparam name="TContext">The context type the options are for.</typeparam>
[Experimental("DRDATA001")]
public sealed class DbContextOptionsBuilder<
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
>
    where TContext : DbContext
{
    /// <summary>Creates a builder whose options have no provider yet.</summary>
    public DbContextOptionsBuilder() => Options = new DbContextOptions<TContext>(null);

    /// <summary>The options built so far.</summary>
    public DbContextOptions<TContext> Options { get; private set; }

    internal DbContextOptionsBuilder<TContext> UseProvider(DatabaseProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        Options = new DbContextOptions<TContext>(provider);
        return this;
    }
}
