#if DATA_DRIVER_POSTGRES
using System.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.DependencyInjection;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// The Saving section's sample of src/Darkraise/Data/README.md: SavingDocumentationTests holds the README's code block
// equal to the lines between the two markers, and Saving_sample runs the sample against the server.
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

    public static async Task Saving_sample(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Notes\" (\"Id\" serial PRIMARY KEY, \"Body\" text NOT NULL)",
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
            await SavingFailures
                .ScalarAsync(scope, "SELECT count(*) FROM \"Notes\"", r => r.GetInt64(0), cancellation)
                .ConfigureAwait(false),
            "the row is gone after the commit"
        );
    }
}
#endif
