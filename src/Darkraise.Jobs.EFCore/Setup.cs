using Microsoft.EntityFrameworkCore;

namespace Darkraise.Jobs.EFCore;

/// <summary>
/// Extension methods for configuring EF Core job storage.
/// </summary>
public static class Setup
{
    /// <summary>
    /// Configures the jobs system to use EF Core for storage.
    /// </summary>
    /// <param name="builder">The jobs builder.</param>
    /// <param name="configureDbContext">Action to configure the DbContext (e.g., UseSqlServer, UseNpgsql).</param>
    /// <returns>The builder for chaining.</returns>
    public static JobsBuilder UseEfCoreStorage(
        this JobsBuilder builder,
        Action<DbContextOptionsBuilder> configureDbContext)
    {
        return builder.UseEfCoreStorage(configureDbContext, _ => { });
    }

    /// <summary>
    /// Configures the jobs system to use EF Core for storage with additional options.
    /// </summary>
    /// <param name="builder">The jobs builder.</param>
    /// <param name="configureDbContext">Action to configure the DbContext (e.g., UseSqlServer, UseNpgsql).</param>
    /// <param name="configureOptions">Action to configure storage options (table prefix, schema, etc.).</param>
    /// <returns>The builder for chaining.</returns>
    public static JobsBuilder UseEfCoreStorage(
        this JobsBuilder builder,
        Action<DbContextOptionsBuilder> configureDbContext,
        Action<EfCoreJobStorageOptions> configureOptions)
    {
        var storageOptions = new EfCoreJobStorageOptions();
        configureOptions(storageOptions);

        var dbOptionsBuilder = new DbContextOptionsBuilder<JobsDbContext>();
        configureDbContext(dbOptionsBuilder);

        var storage = new EfCoreJobStorage(dbOptionsBuilder.Options, storageOptions);

        if (storageOptions.AutoCreateTables)
        {
            storage.EnsureStorageCreated();
        }

        return builder.UseStorage(storage);
    }
}
