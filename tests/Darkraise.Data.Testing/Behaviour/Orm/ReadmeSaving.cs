#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.ComponentModel.DataAnnotations;
using System.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.DependencyInjection;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// The Saving section's samples of src/Darkraise/Data/README.md: SavingDocumentationTests holds each README code block
// equal to the lines between its two markers, and a row of this class runs each sample against the server.
public static class ReadmeSaving
{
    // README:saving
    public sealed class Note
    {
        public int Id { get; set; }

        public string Body { get; set; } = "";
    }

    public sealed class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
    {
        public DbSet<Note> Notes => Set<Note>();
    }

    public static void Register(IServiceRegistry registry, string connectionString) =>
        registry.AddDbContext<AppDb>(o => o.UsePostgres(connectionString).EnableRetryOnFailure());

    public static async Task<(int Written, int Updated, EntityState State, Note Note, Note? Found)> SampleAsync(
        DbContextOptions<AppDb> options,
        CancellationToken cancellation
    )
    {
        await using var db = new AppDb(options);
        var note = new Note { Body = "first" };
        db.Notes.Add(note); // Added; an int Id generated on add stays 0
        int written = await db.SaveChangesAsync(cancellation); // 1; note.Id now holds the database's value

        Note? found = await db.Notes.FindAsync([note.Id], cancellation); // the same instance, no I/O
        found!.Body = "changed";
        EntityState state = db.Entry(found).State; // Modified
        int updated = await db.SaveChangesAsync(cancellation); // 1: UPDATE "Notes" SET "Body" = $1 WHERE "Id" = $2

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellation
        );
        db.Notes.Remove(found);
        await db.SaveChangesAsync(cancellation); // joins the transaction
        await transaction.CommitAsync(cancellation);
        return (written, updated, state, note, found);
    }

    // README:end

    // README:concurrency
    public sealed class Page
    {
        public int Id { get; set; }

        public string Title { get; set; } = "";

        public string Body { get; set; } = "";

        [Timestamp]
        public uint Version { get; set; } // the row version: PostgreSQL's xmin, which the database writes
    }

    public sealed class Wiki(DbContextOptions<Wiki> options) : DbContext(options)
    {
        public DbSet<Page> Pages => Set<Page>();
    }

    public static async Task<(int Attempts, Page Page)> ConcurrencySampleAsync(
        DbContextOptions<Wiki> options,
        CancellationToken cancellation
    )
    {
        await using var db = new Wiki(options);
        var page = new Page { Title = "Draft", Body = "first" };
        db.Pages.Add(page);
        await db.SaveChangesAsync(cancellation); // page.Version now holds the row's xmin

        await using (var other = new Wiki(options)) // another writer changes the row meanwhile
        {
            Page theirs = (await other.Pages.FindAsync([page.Id], cancellation))!;
            theirs.Title = "Theirs";
            await other.SaveChangesAsync(cancellation);
        }

        page.Body = "mine";
        int attempts = 0;
        bool saved = false;
        while (!saved)
        {
            try
            {
                attempts++;
                // UPDATE "Pages" SET "Body" = $1 WHERE "Id" = $2 AND "xmin" = $3::text::xid RETURNING "xmin"::text::bigint
                await db.SaveChangesAsync(cancellation);
                saved = true;
            }
            catch (DbUpdateConcurrencyException conflict) when (attempts < 4) // the row changed: nothing was written
            {
                foreach (EntityEntry entry in conflict.Entries)
                {
                    PropertyValues proposed = entry.CurrentValues;
                    PropertyValues? database = await entry.GetDatabaseValuesAsync(cancellation);
                    if (database is null)
                    {
                        entry.State = EntityState.Detached; // the row is gone: its pending change is dropped
                        continue;
                    }
                    foreach (string property in proposed.Properties)
                    {
                        // decide per property; here the row's value wins wherever this context changed nothing
                        if (!entry.Property(property).IsModified)
                            proposed[property] = database[property];
                    }
                    entry.OriginalValues.SetValues(database); // the next save checks against the row as it is now
                }
            }
        }
        return (attempts, page); // 2 attempts; the row holds Title "Theirs" and Body "mine"
    }

    // README:end

    // README:savepoints
    public static async Task<List<string>> SavepointSampleAsync(DbContextOptions<AppDb> options, CancellationToken cancellation)
    {
        await using var db = new AppDb(options);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellation);
        db.Notes.Add(new Note { Body = "kept" });
        await db.SaveChangesAsync(cancellation);

        await transaction.CreateSavepointAsync("before import", cancellation); // SAVEPOINT "before import"
        var dropped = new Note { Body = "dropped" };
        db.Notes.Add(dropped);
        await db.SaveChangesAsync(cancellation);
        await transaction.RollbackToSavepointAsync("before import", cancellation); // the second row is gone, the name is kept
        db.Entry(dropped).State = EntityState.Detached; // the tracker is not rolled back: it still held the note as Unchanged

        await transaction.ReleaseSavepointAsync("before import", cancellation);
        await transaction.CommitAsync(cancellation);
        return await db.Notes.OrderBy(n => n.Id).Select(n => n.Body).ToListAsync(cancellation); // kept
    }

    // README:end

    public static async Task Saving_sample(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "CREATE TABLE \"Notes\" (\"Id\" serial PRIMARY KEY, \"Body\" text NOT NULL)",
                    "CREATE TABLE `Notes` (`Id` int AUTO_INCREMENT PRIMARY KEY, `Body` longtext NOT NULL)",
                    "CREATE TABLE [Notes] ([Id] int IDENTITY PRIMARY KEY, [Body] nvarchar(max) NOT NULL)"
                ),
                cancellation
            )
            .ConfigureAwait(false);

        (int written, int updated, EntityState state, Note note, Note? found) = await SampleAsync(
                scope.Options<AppDb>(),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(1, written, "the first save's rows");
        Check.Equal(EntityState.Modified, state, "the changed note's state before its save");
        Check.Equal(1, updated, "the update's rows");
        Check.True(note.Id > 0, "the key is read back");
        Check.True(ReferenceEquals(note, found), "FindAsync returns the added instance");
        Check.Equal(
            0L,
            await SavingFailures.CountAsync(scope, "Notes", cancellation).ConfigureAwait(false),
            "the row is gone after the commit"
        );
    }

    public static async Task Concurrency(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        DbContextOptions<Wiki> options = scope.Options<Wiki>();
        await using (var db = new Wiki(options))
            await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);

        (int attempts, Page page) = await ConcurrencySampleAsync(options, cancellation).ConfigureAwait(false);
        Check.Equal(2, attempts, "the first save conflicts and the second writes");
        await using var read = new Wiki(options);
        Page row = await read.Pages.AsNoTracking().SingleAsync(cancellation).ConfigureAwait(false);
        Check.Equal(("Theirs", "mine"), (row.Title, row.Body), "the row holds the other writer's title and this context's body");
        Check.Equal(("Theirs", "mine"), (page.Title, page.Body), "the entity holds what its save wrote");
        Check.Equal(row.Version, page.Version, "the entity holds the row version its save read back");
    }

    public static async Task Savepoints(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        DbContextOptions<AppDb> options = scope.Options<AppDb>();
        await using (var db = new AppDb(options))
            await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);

        List<string> bodies = await SavepointSampleAsync(options, cancellation).ConfigureAwait(false);
        Check.Equal("kept", string.Join(", ", bodies), "the notes the sample reads after its commit");
        await using var read = new AppDb(options);
        List<string> rows = await read
            .Notes.AsNoTracking()
            .OrderBy(n => n.Id)
            .Select(n => n.Body)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal("kept", string.Join(", ", rows), "the committed rows");
    }
}
#endif
