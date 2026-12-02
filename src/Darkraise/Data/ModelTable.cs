using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers;

namespace Darkraise.Data;

/// <summary>The process-wide models, one per context runtime type and provider model key.</summary>
[Experimental("DRDATA001")]
internal static class ModelTable
{
    private static readonly ConcurrentDictionary<(Type Context, object ModelKey), Entry> Models = new();

    /// <summary>Returns the model of <paramref name="context"/>'s type, building it on the first call.</summary>
    /// <param name="context">The context whose operation needs the model; a build runs its <c>OnModelCreating</c>.</param>
    /// <param name="options">The context's options.</param>
    /// <returns>The model shared by every context of that type and provider.</returns>
    /// <exception cref="InvalidOperationException">
    /// The options have no provider, were built for a context type <paramref name="context"/> is not, or name another
    /// <c>TContext</c> than the options the model was built from; or the model cannot be built.
    /// </exception>
    public static RuntimeModel GetOrBuild(DbContext context, DbContextOptions options)
    {
        Type contextType = context.GetType();
        string contextName = contextType.Name;
        Type optionsType = options.ContextType;
        DatabaseProvider provider =
            options.Provider
            ?? throw new InvalidOperationException(
                $"{contextName} has no database provider. Build its options with a provider, as in "
                    + $"new DbContextOptionsBuilder<{optionsType.Name}>().UsePostgres(connectionString).Options."
            );
        if (!optionsType.IsAssignableFrom(contextType))
        {
            throw new InvalidOperationException(
                $"{contextName} was given DbContextOptions<{optionsType.Name}>, and {contextName} is not a {optionsType.Name}. "
                    + $"Build its options with DbContextOptionsBuilder<{contextName}>."
            );
        }

        (Type, object) key = (contextType, provider.ModelKey);
        if (!Models.TryGetValue(key, out Entry? entry))
        {
            ModelBuilder modelBuilder = new();
            SetDiscovery.Discover(context, optionsType, modelBuilder);
            context.CreateModel(modelBuilder);
            entry = Models.GetOrAdd(
                key,
                new Entry(optionsType, modelBuilder.Build(contextType, provider.Mapping, NullabilityReaders.Create()))
            );
        }

        if (entry.OptionsContextType != optionsType)
        {
            throw new InvalidOperationException(
                $"The model of {contextName} was built from DbContextOptions<{entry.OptionsContextType.Name}>, and this "
                    + $"{contextName} was given DbContextOptions<{optionsType.Name}>. Every {contextName} takes options of one "
                    + "context type, because those options' sets make its model."
            );
        }

        return entry.Model;
    }

    // The TContext the model was built from, whose sets made it.
    private sealed record Entry(Type OptionsContextType, RuntimeModel Model);
}
