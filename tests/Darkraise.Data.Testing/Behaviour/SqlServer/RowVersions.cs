#if DATA_DRIVER_SQLSERVER
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

// Both row versions SQL Server's model takes (owner decision 4): a byte[] is the server's rowversion, which every write
// moves, and a uint is a bigint counter the save moves, as on MySQL.
public static class RowVersions
{
    // A6, in a database that compares case and in one that does not.
    public static async Task Sqlserver_row_versions(DatabaseServer server, CancellationToken cancellation)
    {
        foreach (bool binary in new[] { true, false })
        {
            await using ServerScope scope = binary
                ? await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false)
                : await SqlServerServerScope.OpenWithServerDefaultCollationAsync(server, cancellation).ConfigureAwait(false);
            await using (var creator = new VersionContext(scope.Options<VersionContext>()))
                await creator.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            await ServerVersionAsync(scope, cancellation).ConfigureAwait(false);
            await CounterAsync(scope, cancellation).ConfigureAwait(false);
        }
    }

    private static async Task ServerVersionAsync(ServerScope scope, CancellationToken cancellation)
    {
        await using var first = new VersionContext(scope.Options<VersionContext>());
        var stamped = new Stamped { Id = 1, Title = "a" };
        first.Stamped.Add(stamped);
        await first.SaveChangesAsync(cancellation).ConfigureAwait(false);
        Check.Equal(8, stamped.Version.Length, "the rowversion read back by the insert");
        byte[] inserted = stamped.Version;

        await using var second = new VersionContext(scope.Options<VersionContext>());
        Stamped other = await second.Stamped.SingleAsync(cancellation).ConfigureAwait(false);
        Check.True(other.Version.SequenceEqual(inserted), "a query reads the same rowversion");
        stamped.Title = "b";
        await first.SaveChangesAsync(cancellation).ConfigureAwait(false);
        Check.True(!stamped.Version.SequenceEqual(inserted), "the update moved the rowversion");
        other.Title = "lost";
        await Check
            .ThrowsAsync<DbUpdateConcurrencyException>(
                () => second.SaveChangesAsync(cancellation),
                "an update checking the rowversion another context moved"
            )
            .ConfigureAwait(false);

        await scope.ExecuteAsync("UPDATE [Stamped] SET [Title] = N'raw'", cancellation).ConfigureAwait(false);
        stamped.Title = "c";
        await Check
            .ThrowsAsync<DbUpdateConcurrencyException>(
                () => first.SaveChangesAsync(cancellation),
                "an update after a write outside the application"
            )
            .ConfigureAwait(false);
        await first.Entry(stamped).ReloadAsync(cancellation).ConfigureAwait(false);
        Check.Equal("raw", stamped.Title, "the reloaded row");
        stamped.Title = "c";
        Check.Equal(1, await first.SaveChangesAsync(cancellation).ConfigureAwait(false), "the save after the reload");

        await using var third = new VersionContext(scope.Options<VersionContext>());
        third.Stamped.Remove(new Stamped { Id = 1, Version = inserted });
        await Check
            .ThrowsAsync<DbUpdateConcurrencyException>(
                () => third.SaveChangesAsync(cancellation),
                "a delete checking an old rowversion"
            )
            .ConfigureAwait(false);
        first.Stamped.Remove(stamped);
        Check.Equal(1, await first.SaveChangesAsync(cancellation).ConfigureAwait(false), "a delete of the present rowversion");
    }

    private static async Task CounterAsync(ServerScope scope, CancellationToken cancellation)
    {
        await using var first = new VersionContext(scope.Options<VersionContext>());
        var counted = new Counted { Id = 1, Title = "a" };
        first.Counted.Add(counted);
        await first.SaveChangesAsync(cancellation).ConfigureAwait(false);
        await using var second = new VersionContext(scope.Options<VersionContext>());
        Counted other = await second.Counted.SingleAsync(cancellation).ConfigureAwait(false);
        counted.Title = "b";
        await first.SaveChangesAsync(cancellation).ConfigureAwait(false);
        Check.Equal((1u, 1L), (counted.Version, await StoredAsync().ConfigureAwait(false)), "the counter after an update");
        other.Title = "lost";
        await Check
            .ThrowsAsync<DbUpdateConcurrencyException>(
                () => second.SaveChangesAsync(cancellation),
                "an update checking the counter another context moved"
            )
            .ConfigureAwait(false);

        await second
            .Counted.Where(c => c.Id == 1)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.Title, "bulk"), cancellation)
            .ConfigureAwait(false);
        Check.Equal(2L, await StoredAsync().ConfigureAwait(false), "the counter after a bulk update");

        // The counter wraps as a uint does, though its bigint column holds more.
        await scope.ExecuteAsync("UPDATE [Counted] SET [Version] = 4294967295", cancellation).ConfigureAwait(false);
        await first.Entry(counted).ReloadAsync(cancellation).ConfigureAwait(false);
        Check.Equal(uint.MaxValue, counted.Version, "the reloaded counter");
        counted.Title = "wrapped";
        await first.SaveChangesAsync(cancellation).ConfigureAwait(false);
        Check.Equal((0u, 0L), (counted.Version, await StoredAsync().ConfigureAwait(false)), "the counter past uint.MaxValue");
        await scope.ExecuteAsync("UPDATE [Counted] SET [Version] = 4294967295", cancellation).ConfigureAwait(false);
        await second
            .Counted.Where(c => c.Id == 1)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.Title, "bulk wrapped"), cancellation)
            .ConfigureAwait(false);
        Check.Equal(0L, await StoredAsync().ConfigureAwait(false), "the counter after a bulk update at uint.MaxValue");

        async Task<long> StoredAsync() =>
            (long)
                (await scope.ReadAsync("SELECT [Version] FROM [Counted] WHERE [Id] = 1", cancellation).ConfigureAwait(false))[0][
                    0
                ]!;
    }

    public sealed class Stamped
    {
        public int Id { get; set; }

        public string Title { get; set; } = "";

        public byte[] Version { get; set; } = [];
    }

    public sealed class Counted
    {
        public int Id { get; set; }

        public string Title { get; set; } = "";

        public uint Version { get; set; }
    }

    public sealed class VersionContext(DbContextOptions<VersionContext> options) : DbContext(options)
    {
        public DbSet<Stamped> Stamped => Set<Stamped>();

        public DbSet<Counted> Counted => Set<Counted>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            modelBuilder.Entity<Stamped>(stamped =>
            {
                stamped.Property(s => s.Id).ValueGeneratedNever();
                stamped.Property(s => s.Version).IsRowVersion();
            });
            modelBuilder.Entity<Counted>(counted =>
            {
                counted.Property(c => c.Id).ValueGeneratedNever();
                counted.Property(c => c.Version).IsRowVersion();
            });
        }
    }
}
#endif
