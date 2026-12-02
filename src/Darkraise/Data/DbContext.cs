using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data;

/// <summary>
/// A session with one database: derive from it, expose the entity sets as properties and configure the model in
/// <c>OnModelCreating</c>. Build the options it takes with <see cref="DbContextOptionsBuilder{TContext}"/>.
/// </summary>
[Experimental("DRDATA001")]
public class DbContext
{
    /// <summary>Creates a context from its options.</summary>
    /// <param name="options">The options, built by <see cref="DbContextOptionsBuilder{TContext}"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    public DbContext(DbContextOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
    }

    internal DbContextOptions Options { get; }
}
