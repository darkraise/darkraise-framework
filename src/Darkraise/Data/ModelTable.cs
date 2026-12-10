using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers;
using Darkraise.Data.Query;
using Darkraise.Logging;

namespace Darkraise.Data;

/// <summary>A built model and the statement texts, queries and ad hoc row types of every context that shares it.</summary>
[Experimental("DRDATA001")]
internal sealed record BuiltModel(RuntimeModel Model, StatementCache Statements, QueryCache Queries, RowTypes RowTypes);

/// <summary>
/// The process-wide models, one per context runtime type, provider model key and context model variant. Concurrent first
/// uses of a key wait for one build; a failed build is not kept.
/// </summary>
[Experimental("DRDATA001")]
internal static class ModelTable
{
    private static readonly ConcurrentDictionary<(Type Context, object ModelKey, object? Variant), Entry> Models = new();

    // The keys whose build runs in the current flow: a lookup of one throws, where waiting would wait on itself.
    private static readonly AsyncLocal<ImmutableHashSet<(Type Context, object ModelKey, object? Variant)>?> Building = new();

    /// <summary>Returns the model of <paramref name="context"/>'s type, building it on the first call.</summary>
    /// <param name="context">The context whose operation needs the model; a build runs its <c>OnModelCreating</c>.</param>
    /// <param name="options">The context's options.</param>
    /// <returns>The model shared by every context of that type, provider and model variant, with its statement cache.</returns>
    /// <exception cref="InvalidOperationException">
    /// The options have no provider, were built for a context type <paramref name="context"/> is not, or name another
    /// <c>TContext</c> than the options the model was built from; the model is being built by this flow; or the model
    /// cannot be built. An exception <c>OnModelCreating</c> or a set getter throws propagates as itself.
    /// </exception>
    public static BuiltModel GetOrBuild(DbContext context, DbContextOptions options)
    {
        Type contextType = context.GetType();
        string contextName = contextType.Name;
        DatabaseProvider provider =
            options.Provider
            ?? throw new InvalidOperationException(
                $"{contextName} has no database provider. Build its options with a provider, as in "
                    + $"new DbContextOptionsBuilder<{options.ContextType.Name}>().UsePostgres(connectionString).Options."
            );
        if (!options.ContextType.IsAssignableFrom(contextType))
        {
            throw new InvalidOperationException(
                $"{contextName} was given DbContextOptions<{options.ContextType.Name}>, and {contextName} is not a "
                    + $"{options.ContextType.Name}. Build its options with DbContextOptionsBuilder<{contextName}>."
            );
        }

        (Type, object, object?) key = (contextType, provider.ModelKey, context.ModelVariant);
        while (true)
        {
            if (Models.TryGetValue(key, out Entry? found))
            {
                // A task started during the build keeps the flow's mark after the build ends, so only a build still in
                // flight is this flow's own.
                if (!found.IsCompleted && Building.Value?.Contains(key) == true)
                {
                    throw new InvalidOperationException(
                        $"The model of {contextName} is being built by this flow: OnModelCreating or a DbSet property getter "
                            + $"of {contextName} needs the model it is building. Keep model work and database work out of both."
                    );
                }
                CheckOptions(found, contextName, options.ContextType);
                return found.Wait();
            }

            Entry started = new(options.ContextType);
            if (Models.TryAdd(key, started))
                return Build(started, key, context, options.ContextType, provider);
        }
    }

    private static BuiltModel Build(
        Entry entry,
        (Type, object, object?) key,
        DbContext context,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type optionsContextType,
        DatabaseProvider provider
    )
    {
        ImmutableHashSet<(Type Context, object ModelKey, object? Variant)>? outer = Building.Value;
        Building.Value = (outer ?? []).Add(key);
        RuntimeModel model;
        try
        {
            ModelBuilder modelBuilder = new();
            SetDiscovery.Discover(context, optionsContextType, modelBuilder);
            context.CreateModel(modelBuilder);
            model = modelBuilder.Build(context.GetType(), provider.Mapping, NullabilityReaders.Create());
        }
        catch (Exception exception)
        {
            // Removed before the waiters wake, so the next use builds again.
            Models.TryRemove(new KeyValuePair<(Type, object, object?), Entry>(key, entry));
            entry.Fail(exception);
            throw;
        }
        finally
        {
            Building.Value = outer;
        }

        BuiltModel built = new(model, new StatementCache(), new QueryCache(context.GetType().FullName!), new RowTypes());
        entry.Complete(built);
        // After Complete: a logger that throws must not leave the entry's waiters waiting.
        if (context.Options.Logger is { } logger && logger.IsEnabled(LogLevel.Debug))
            logger.Debug($"Model built for {context.GetType().Name}:{Environment.NewLine}{model.ToDebugString()}");
        return built;
    }

    // The options' TContext names the sets that make the model, so one runtime type takes one TContext.
    private static void CheckOptions(Entry entry, string contextName, Type optionsContextType)
    {
        if (entry.OptionsContextType == optionsContextType)
            return;
        throw new InvalidOperationException(
            $"The model of {contextName} is built from DbContextOptions<{entry.OptionsContextType.Name}>, and this "
                + $"{contextName} was given DbContextOptions<{optionsContextType.Name}>. Every {contextName} takes options of "
                + "one context type, because those options' sets make its model."
        );
    }

    // One build of a key: the TContext it is built from, and the model or the exception its waiters receive. It holds
    // no reference to the context that started it.
    private sealed class Entry(Type optionsContextType)
    {
        private readonly TaskCompletionSource<BuiltModel> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Type OptionsContextType { get; } = optionsContextType;

        public bool IsCompleted => completion.Task.IsCompleted;

        // Blocks until the build ends; rethrows a failed build's exception itself. GetModel is synchronous, so a caller
        // that joins another thread's build has nothing to do but wait for it.
        public BuiltModel Wait() => completion.Task.GetAwaiter().GetResult();

        public void Complete(BuiltModel model) => completion.SetResult(model);

        public void Fail(Exception exception)
        {
            completion.SetException(exception);
            // Observed here: a build nobody waited on must not raise TaskScheduler.UnobservedTaskException later.
            _ = completion.Task.Exception;
        }
    }
}
