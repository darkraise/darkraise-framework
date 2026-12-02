using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Providers;

namespace Darkraise.Data;

/// <summary>The options of a context of type <typeparamref name="TContext"/>.</summary>
/// <typeparam name="TContext">The context type the options were built for.</typeparam>
[Experimental("DRDATA001")]
public sealed class DbContextOptions<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext>
    : DbContextOptions
    where TContext : DbContext
{
    internal DbContextOptions(DatabaseProvider? provider)
        : base(typeof(TContext), provider) { }
}
