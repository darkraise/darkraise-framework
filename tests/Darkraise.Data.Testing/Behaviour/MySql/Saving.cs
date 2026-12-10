#if DATA_DRIVER_MYSQL
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// Saving on MySQL alone: the read-back select spec §3.6 pairs with a statement when the database has no RETURNING.
public static class Saving
{
    // A14: the table lacks a column the model reads back, so the insert's read-back select fails; the insert ran in the
    // save's own transaction, which rolls back, so no row is committed.
    public static async Task Mysql_saving_failed_read_back_commits_nothing(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                "CREATE TABLE `Note` (`Id` int AUTO_INCREMENT PRIMARY KEY, `Body` longtext NOT NULL, `Topic` longtext NOT NULL)",
                cancellation
            )
            .ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());
        var note = new Note { Body = "a" };
        context.Note.Add(note);

        DbUpdateException failure = await Check
            .ThrowsAsync<DbUpdateException>(
                () => context.SaveChangesAsync(cancellation),
                "a read-back select of a missing column"
            )
            .ConfigureAwait(false);
        Check.True(failure.Entries.Any(e => ReferenceEquals(e.Entity, note)), "the failure names the insert's entry");
        Check.Equal(0, note.Id, "no key reaches the entity");
        IReadOnlyList<object?[]> rows = await scope.ReadAsync("SELECT count(*) FROM `Note`", cancellation).ConfigureAwait(false);
        Check.Equal(0L, (long)rows[0][0]!, "rows committed");
    }
}
#endif
