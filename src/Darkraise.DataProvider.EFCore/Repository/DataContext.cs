using Darkraise.DataProvider.EFCore.Interceptor;
using Darkraise.DataProvider.Interceptor.Arguments;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Darkraise.DataProvider.EFCore.Repository;

/// <summary>
/// DbContext implementation with interceptor support.
/// </summary>
public class DataContext : DbContext
{
    private readonly Action<ModelBuilder>? _onModelCreatingHandler;

    internal readonly Type BoundedContextType;

    protected virtual int MaxSavingLoop => 10;

    public readonly DataEvent Events;
    public readonly RepositoryContext RepositoryContext;

    internal DataContext(
        Type boundedContextType,
        DbContextOptionsBuilder optionBuilder,
        Action<ModelBuilder>? onModelCreatingHandler
    )
        : base(optionBuilder.Options)
    {
        BoundedContextType = boundedContextType;

        _onModelCreatingHandler = onModelCreatingHandler;

        RepositoryContext = new RepositoryContext(this);
        Events = new DataEvent(RepositoryContext);
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.ReplaceService<IModelCacheKeyFactory, ModelCacheKeyFactory>();
        base.OnConfiguring(optionsBuilder);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        _onModelCreatingHandler?.Invoke(modelBuilder);
    }

    public override int SaveChanges()
    {
        using var tracker = new ChangeSetTracker(ChangeTracker);

        Events.NotifyStart();

        var changeSet = ProcessBeforeSaving(tracker);

        int result = 0;
        int loopCount = 0;
        var hasExistingTransaction = Database.CurrentTransaction != null;
        var trans = hasExistingTransaction ? null : Database.BeginTransaction();
        try
        {
            for (var i = 0; i < MaxSavingLoop && ChangeTracker.HasChanges(); i++, loopCount++)
            {
                using var scopeTracker = tracker.NewScope();

                result += base.SaveChanges(true);

                Events.NotifyAfterSaving(changeSet);

                changeSet = ProcessBeforeSaving(scopeTracker);
            }

            trans?.Commit();
        }
        catch
        {
            trans?.Rollback();
            throw;
        }
        finally
        {
            trans?.Dispose();
        }

        if (loopCount >= MaxSavingLoop && ChangeTracker.HasChanges())
        {
            System.Diagnostics.Trace.TraceWarning(
                $"[DataContext] SaveChanges reached the maximum iteration limit ({MaxSavingLoop}). "
                    + "Some interceptor-triggered changes may not have been persisted. "
                    + "Consider increasing MaxSavingLoop or reviewing interceptor logic."
            );
        }

        Events.NotifyCompleted(RepositoryContext, new Lazy<ChangeSet>(() => tracker.GetChanges()!));
        return result;
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        return SaveChangesInternalAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private async Task<int> SaveChangesInternalAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken)
    {
        using var tracker = new ChangeSetTracker(ChangeTracker);

        Events.NotifyStart();

        var changeSet = ProcessBeforeSaving(tracker);

        int result = 0;
        int loopCount = 0;
        var hasExistingTransaction = Database.CurrentTransaction != null;
        var trans = hasExistingTransaction ? null : await Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            for (var i = 0; i < MaxSavingLoop && ChangeTracker.HasChanges(); i++, loopCount++)
            {
                using var scopeTracker = tracker.NewScope();

                result += await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);

                Events.NotifyAfterSaving(changeSet);

                changeSet = ProcessBeforeSaving(scopeTracker);
            }

            if (trans != null)
                await trans.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (trans != null)
                await trans.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
        finally
        {
            if (trans != null)
                await trans.DisposeAsync().ConfigureAwait(false);
        }

        if (loopCount >= MaxSavingLoop && ChangeTracker.HasChanges())
        {
            System.Diagnostics.Trace.TraceWarning(
                $"[DataContext] SaveChangesAsync reached the maximum iteration limit ({MaxSavingLoop}). "
                    + "Some interceptor-triggered changes may not have been persisted. "
                    + "Consider increasing MaxSavingLoop or reviewing interceptor logic."
            );
        }

        Events.NotifyCompleted(RepositoryContext, new Lazy<ChangeSet>(() => tracker.GetChanges()!));
        return result;
    }

    private ChangeSet? ProcessBeforeSaving(ChangeSetTracker tracker)
    {
        var changeSet = tracker.GetChanges();
        if (changeSet == null)
        {
            return null;
        }

        for (var i = 0; i < MaxSavingLoop && changeSet != null; i++)
        {
            using var scope = tracker.NewScope();
            Events.NotifyBeforeSaving(changeSet);
            changeSet = scope.GetChanges();
        }

        return tracker.GetChanges();
    }
}
