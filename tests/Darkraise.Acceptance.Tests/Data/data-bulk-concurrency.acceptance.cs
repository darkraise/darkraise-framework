#pragma warning disable CA1002, CA1812, CA1819, CA1859, CA2000, CA2227, CA1822, CA1707, CA1062, CA1716, CA1725, CA1720, CA1034, CA1724, CA1050, CA2201, CA1861, CA1305, CA1310, CA1307, CA1308, CA1303, CA1852, CA1515, CA1002 // test entities, contexts disposed by their helpers
using System.ComponentModel.DataAnnotations;
using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Metadata;
using Darkraise.Data.Testing;
using Darkraise.Data.Testing.Behaviour.Postgres;
using Xunit;

namespace Darkraise.Tests.Data;

// Acceptance tests of docs/dforge/specs/2026-12-08-data-bulk-concurrency-design.md, written from its Acceptance section.
// Server tests run once per announced PostgreSQL server (RqDb), each in a throwaway database.

public enum BcStatus
{
    Open = 0,
    Closed = 1,
    Frozen = 2,
}

public sealed class BcBranch
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public decimal Rate { get; set; }

    public List<BcAccount> Accounts { get; set; } = [];
}

public sealed class BcAccount
{
    public int Id { get; set; }

    public string Owner { get; set; } = "";

    public decimal Balance { get; set; }

    public BcStatus Status { get; set; }

    public string? Note { get; set; }

    public int? BranchId { get; set; }

    public BcBranch? Branch { get; set; }

    public List<BcEntry> Entries { get; set; } = [];

    [ConcurrencyCheck]
    public int Version { get; set; }
}

public sealed class BcEntry
{
    public int Id { get; set; }

    public int AccountId { get; set; }

    public decimal Amount { get; set; }

    public DateTime At { get; set; }
}

public sealed class BcDocument
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    [Timestamp]
    public uint Version { get; set; }

    [ConcurrencyCheck]
    public string? Tag { get; set; }

    public int? ReplacesId { get; set; }

    public BcDocument? Replaces { get; set; }

    public int? SeeAlsoId { get; set; }

    public BcDocument? SeeAlso { get; set; }
}

public sealed class BcPair
{
    public int A { get; set; }

    public int B { get; set; }

    public int Val { get; set; }
}

public sealed class BcAuditLine
{
    public string Text { get; set; } = "";

    public int Weight { get; set; }
}

public sealed class BcDb(DbContextOptions<BcDb> options) : DbContext(options)
{
    public DbSet<BcBranch> Branches => Set<BcBranch>();

    public DbSet<BcAccount> Accounts => Set<BcAccount>();

    public DbSet<BcEntry> Entries => Set<BcEntry>();

    public DbSet<BcDocument> Documents => Set<BcDocument>();

    public DbSet<BcPair> Pairs => Set<BcPair>();

    public DbSet<BcAuditLine> AuditLines => Set<BcAuditLine>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BcBranch>();
        modelBuilder.Entity<BcAccount>().HasOne(a => a.Branch).WithMany(b => b.Accounts).HasForeignKey(a => a.BranchId);
        modelBuilder.Entity<BcAccount>().HasMany(a => a.Entries).WithOne().HasForeignKey(e => e.AccountId);
        modelBuilder.Entity<BcEntry>();
        modelBuilder.Entity<BcDocument>().HasOne(d => d.Replaces).WithMany().HasForeignKey(d => d.ReplacesId);
        modelBuilder.Entity<BcDocument>().HasOne(d => d.SeeAlso).WithMany().HasForeignKey(d => d.SeeAlsoId);
        modelBuilder.Entity<BcPair>().HasKey(p => new { p.A, p.B });
        modelBuilder.Entity<BcAuditLine>().HasNoKey().ToTable("AuditLines");
    }
}

internal static class Bc
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static BcDb Open(RqDb server) => server.Open<BcDb>(o => new BcDb(o));

    /// <summary>A second, independent context of the same database.</summary>
    public static BcDb Other(RqDb server) => Open(server);

    public static async Task<BcDb> CreateAsync(RqDb server)
    {
        BcDb db = Open(server);
        Assert.True(await db.Database.EnsureCreatedAsync(Ct));
        return db;
    }

    /// <summary>Two branches and five accounts (three with entries), saved; returns the seeded accounts in id order.</summary>
    public static async Task<BcAccount[]> SeedAsync(BcDb db)
    {
        BcBranch east = new() { Name = "east", Rate = 2m };
        BcBranch west = new() { Name = "west", Rate = 3m };
        BcAccount[] accounts =
        [
            new()
            {
                Owner = "ann",
                Balance = 100m,
                Status = BcStatus.Open,
                Branch = east,
                Note = "n1",
            },
            new()
            {
                Owner = "bob",
                Balance = 200m,
                Status = BcStatus.Open,
                Branch = west,
            },
            new()
            {
                Owner = "cy",
                Balance = 300m,
                Status = BcStatus.Closed,
                Branch = east,
            },
            new()
            {
                Owner = "di",
                Balance = 400m,
                Status = BcStatus.Frozen,
            },
            new()
            {
                Owner = "ed",
                Balance = 500m,
                Status = BcStatus.Open,
                Branch = west,
            },
        ];
        db.Branches.AddRange(east, west);
        db.Accounts.AddRange(accounts);
        await db.SaveChangesAsync(Ct);
        DateTime d = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        db.Entries.AddRange(
            new BcEntry
            {
                AccountId = accounts[0].Id,
                Amount = 5m,
                At = d,
            },
            new BcEntry
            {
                AccountId = accounts[0].Id,
                Amount = 50m,
                At = d.AddDays(10),
            },
            new BcEntry
            {
                AccountId = accounts[1].Id,
                Amount = 7m,
                At = d.AddDays(20),
            },
            new BcEntry
            {
                AccountId = accounts[2].Id,
                Amount = 70m,
                At = d.AddDays(30),
            }
        );
        await db.SaveChangesAsync(Ct);
        return accounts;
    }

    public static async Task<(
        int Id,
        string Owner,
        decimal Balance,
        BcStatus Status,
        string? Note,
        int? BranchId,
        int Version
    )[]> RowsAsync(RqDb server)
    {
        BcDb read = Open(server);
        List<BcAccount> rows = await read.Accounts.AsNoTracking().OrderBy(a => a.Owner).ToListAsync(Ct);
        return [.. rows.Select(a => (a.Id, a.Owner, a.Balance, a.Status, a.Note, a.BranchId, a.Version))];
    }

    public static string[] Writes(RqDb server) =>
        [
            .. server
                .Log.Sent()
                .Where(s => s.StartsWith("UPDATE", StringComparison.Ordinal) || s.StartsWith("DELETE", StringComparison.Ordinal)),
        ];

    public static string One(string[] sent, string prefix)
    {
        string[] match = [.. sent.Where(s => s.StartsWith(prefix, StringComparison.Ordinal))];
        Assert.True(match.Length == 1, $"expected one '{prefix}' text, got {match.Length}: " + string.Join("\n", sent));
        return match[0];
    }
}

public sealed class DataBulkConcurrencyAcceptance
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A1 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A1_direct_update_and_delete_send_one_parameterized_statement_and_equal_linq_to_objects()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            await Bc.SeedAsync(db);
            var before = await Bc.RowsAsync(server);
            BcStatus s = BcStatus.Open;
            decimal rate = 1.5m;
            string note = "bulk-note-sentinel";
            server.Log.Clear();

            int n = await db
                .Accounts.Where(a => a.Status == s)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, a => a.Balance * rate).SetProperty(a => a.Note, note), Ct);

            string[] sent = Bc.Writes(server);
            string text = Bc.One(sent, "UPDATE \"Accounts\"");
            Assert.Single(sent);
            Assert.Contains(" SET ", text);
            Assert.Contains(" WHERE ", text);
            Assert.Contains("$1", text);
            Assert.DoesNotContain("bulk-note-sentinel", text);
            Assert.DoesNotContain("1.5", text);
            Assert.Equal(3, n);
            var expected = before.Select(r => r.Status == s ? r with { Balance = r.Balance * rate, Note = note } : r);
            Assert.Equal(expected, await Bc.RowsAsync(server));

            // AsNoTracking, AsSplitQuery and AsSingleQuery change neither text
            foreach (
                var shaped in new Func<IQueryable<BcAccount>, IQueryable<BcAccount>>[]
                {
                    q => q.AsNoTracking(),
                    q => q.AsSplitQuery(),
                    q => q.AsSingleQuery(),
                }
            )
            {
                server.Log.Clear();
                await shaped(db.Accounts.Where(a => a.Status == s))
                    .ExecuteUpdateAsync(
                        u => u.SetProperty(a => a.Balance, a => a.Balance * rate).SetProperty(a => a.Note, note),
                        Ct
                    );
                Assert.Equal(text, Bc.One(Bc.Writes(server), "UPDATE"));
            }

            DateTime cutoff = new(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc);
            server.Log.Clear();
            int deleted = await db.Entries.Where(e => e.At < cutoff).ExecuteDeleteAsync(Ct);
            string del = Bc.One(Bc.Writes(server), "DELETE FROM \"Entries\"");
            Assert.Contains(" WHERE ", del);
            Assert.Equal(2, deleted);
            Assert.Equal(2, await db.Entries.CountAsync(Ct));

            Assert.Equal(
                0,
                await db.Accounts.Where(a => a.Owner == "nobody").ExecuteUpdateAsync(u => u.SetProperty(a => a.Note, "x"), Ct)
            );
            Assert.Equal(0, await db.Accounts.Where(a => a.Owner == "nobody").ExecuteDeleteAsync(Ct));

            // no Where: every row
            Assert.Equal(5, await db.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.Note, "all"), Ct));
            Assert.All(await Bc.RowsAsync(server), r => Assert.Equal("all", r.Note));
            Assert.Equal(2, await db.Entries.ExecuteDeleteAsync(Ct));
            Assert.Equal(0, await db.Entries.CountAsync(Ct));
        });
    }

    // A2 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A2_collection_subqueries_and_scalar_subquery_values_stay_direct_and_equal_linq_to_objects()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            BcAccount[] seeded = await Bc.SeedAsync(db);
            var before = await Bc.RowsAsync(server);
            decimal x = 6m;
            server.Log.Clear();
            int n = await db
                .Accounts.Where(a => a.Entries.Any(e => e.Amount > x))
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, a => a.Entries.Sum(e => e.Amount)), Ct);
            string text = Bc.One(Bc.Writes(server), "UPDATE");
            Assert.DoesNotContain(" FROM (", text);
            Assert.Equal(3, n);
            // ann: 5+50, bob: 7, cy: 70 (all have an entry above 6)
            var after = await Bc.RowsAsync(server);
            Assert.Equal(55m, after[0].Balance);
            Assert.Equal(7m, after[1].Balance);
            Assert.Equal(70m, after[2].Balance);
            Assert.Equal(before[3], after[3]);
            Assert.Equal(before[4], after[4]);

            // a scalar subquery value over accounts without entries: Sum of none is 0 in SQL terms (COALESCE) or NULL; the
            // statement must not throw and must touch exactly the rows the predicate selects
            int m = await db
                .Accounts.Where(a => !a.Entries.Any())
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Note, a => a.Owner), Ct);
            Assert.Equal(2, m);
            after = await Bc.RowsAsync(server);
            Assert.Equal("di", after[3].Note);
            Assert.Equal("ed", after[4].Note);

            // shadow property through EF.Property, enum, nullable set to null, key set to a new value
            await db
                .Accounts.Where(a => a.Owner == "ann")
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Status, BcStatus.Frozen), Ct);
            await db.Accounts.Where(a => a.Owner == "ann").ExecuteUpdateAsync(u => u.SetProperty(a => a.Note, (string?)null), Ct);
            int newKey = 9000;
            await db.Accounts.Where(a => a.Owner == "di").ExecuteUpdateAsync(u => u.SetProperty(a => a.Id, newKey), Ct);
            after = await Bc.RowsAsync(server);
            Assert.Equal(BcStatus.Frozen, after.Single(r => r.Owner == "ann").Status);
            Assert.Null(after.Single(r => r.Owner == "ann").Note);
            Assert.Equal(9000, after.Single(r => r.Owner == "di").Id);
            _ = seeded;
        });
    }

    [Fact]
    public async Task A2_shadow_property_set_through_EF_Property_equals_linq_to_objects()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcShadowDb db = server.Open<BcShadowDb>(o => new BcShadowDb(o));
            await db.Database.EnsureCreatedAsync(Ct);
            db.Shadows.AddRange(new BcShadow { Name = "a" }, new BcShadow { Name = "b" });
            await db.SaveChangesAsync(Ct);
            int n = await db
                .Shadows.Where(s => s.Name == "a")
                .ExecuteUpdateAsync(u => u.SetProperty(s => EF.Property<int>(s, "Rank"), 7), Ct);
            Assert.Equal(1, n);
            Assert.Equal([7, 0], await db.Shadows.OrderBy(s => s.Name).Select(s => EF.Property<int>(s, "Rank")).ToListAsync(Ct));
        });
    }

    // A3 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A3_keyed_form_covers_navigation_paging_distinct_set_operations_selectmany_and_composite_keys()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            await Bc.SeedAsync(db);
            string east = "east";

            // reference navigation in the filter and in a set value
            server.Log.Clear();
            int n = await db
                .Accounts.Where(a => a.Branch!.Name == east)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, a => a.Balance * a.Branch!.Rate), Ct);
            string text = Bc.One(Bc.Writes(server), "UPDATE");
            Assert.Equal(2, n);
            Assert.Contains("FROM (", text);
            Assert.Contains("SET \"Balance\" = \"u\".\"Balance\" * \"s\".\"v0\"", text);
            var rows = await Bc.RowsAsync(server);
            Assert.Equal(200m, rows[0].Balance); // ann 100 * 2
            Assert.Equal(600m, rows[2].Balance); // cy 300 * 2
            Assert.Equal(200m, rows[1].Balance);

            // an account with no branch does not match, and a branch value sets NULL
            await db.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.Note, a => a.Branch!.Name), Ct);
            rows = await Bc.RowsAsync(server);
            Assert.Equal("east", rows[0].Note);
            Assert.Null(rows[3].Note);
            Assert.Equal(0, await db.Accounts.Where(a => a.Branch!.Name == "none").ExecuteDeleteAsync(Ct));

            // OrderBy / Skip / Take
            string[] byId = [.. await db.Accounts.AsNoTracking().OrderBy(a => a.Id).Select(a => a.Owner).ToListAsync(Ct)];
            string[] page = [.. byId.Skip(1).Take(2)];
            server.Log.Clear();
            n = await db
                .Accounts.OrderBy(a => a.Id)
                .Skip(1)
                .Take(2)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Version, 5), Ct);
            Assert.Equal(2, n);
            text = Bc.One(Bc.Writes(server), "UPDATE");
            Assert.Contains("FROM (", text);
            Assert.Contains("LIMIT", text);
            rows = await Bc.RowsAsync(server);
            Assert.Equal(page.Order(), rows.Where(r => r.Version == 5).Select(r => r.Owner).Order());

            // Distinct, Concat and Union count distinct target rows
            n = await db
                .Accounts.Where(a => a.Version == 5)
                .Distinct()
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Version, 6), Ct);
            Assert.Equal(2, n);
            int c = await db
                .Accounts.Where(a => a.Owner == "ann")
                .Concat(db.Accounts.Where(a => a.Owner == "ann"))
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Version, 2), Ct);
            Assert.Equal(1, c);
            int un = await db
                .Accounts.Where(a => a.Owner == "ann")
                .Union(db.Accounts.Where(a => a.Owner == "di"))
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Version, 3), Ct);
            Assert.Equal(2, un);
            rows = await Bc.RowsAsync(server);
            Dictionary<string, int> expectedVersions = byId.ToDictionary(o => o, o => page.Contains(o) ? 6 : 0);
            expectedVersions["ann"] = 3;
            expectedVersions["di"] = 3;
            Assert.Equal(expectedVersions.OrderBy(p => p.Key).Select(p => p.Value), rows.Select(r => r.Version));

            // SelectMany through a navigation
            n = await db
                .Branches.Where(b => b.Name == "west")
                .SelectMany(b => b.Accounts)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Version, 9), Ct);
            Assert.Equal(2, n);
            Assert.Equal(9, (await Bc.RowsAsync(server))[4].Version);

            // composed FromSql root
            n = await db
                .Accounts.FromSql($"SELECT * FROM \"Accounts\" WHERE \"Owner\" = 'di'")
                .Where(a => a.Version >= 0)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Version, 11), Ct);
            Assert.Equal(1, n);
            Assert.Equal(11, (await Bc.RowsAsync(server))[3].Version);

            // composite key
            db.Pairs.AddRange(
                new BcPair
                {
                    A = 1,
                    B = 1,
                    Val = 1,
                },
                new BcPair
                {
                    A = 1,
                    B = 2,
                    Val = 2,
                },
                new BcPair
                {
                    A = 2,
                    B = 1,
                    Val = 3,
                }
            );
            await db.SaveChangesAsync(Ct);
            server.Log.Clear();
            n = await db
                .Pairs.OrderBy(p => p.A)
                .ThenBy(p => p.B)
                .Take(2)
                .ExecuteUpdateAsync(u => u.SetProperty(p => p.Val, 0), Ct);
            Assert.Equal(2, n);
            text = Bc.One(Bc.Writes(server), "UPDATE");
            Assert.Contains("\"A\"", text);
            Assert.Contains("\"B\"", text);
            Assert.Equal(1, await db.Pairs.OrderBy(p => p.A).ThenBy(p => p.B).Take(1).ExecuteDeleteAsync(Ct));
            server.Log.Clear();
            Assert.Equal(1, await db.Pairs.OrderBy(p => p.A).ThenBy(p => p.B).Take(1).ExecuteDeleteAsync(Ct));
            text = Bc.One(Bc.Writes(server), "DELETE");
            Assert.Contains("USING (", text);
            Assert.Equal(1, await db.Pairs.CountAsync(Ct));
        });
    }

    [Fact]
    public async Task A3_keyed_set_value_over_a_FromSql_root_reads_the_roots_value_and_a_raw_root_elsewhere_reads_the_target()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            await Bc.SeedAsync(db);
            // the SQL of the root rewrites Balance: the value written is derived from the root's Balance (999)
            int n = await db
                .Accounts.FromSql(
                    $"SELECT \"Id\", \"Owner\", 999::numeric AS \"Balance\", \"Status\", \"Note\", \"BranchId\", \"Version\" FROM \"Accounts\""
                )
                .Where(a => a.Owner == "ann")
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, a => a.Balance + 1), Ct);
            Assert.Equal(1, n);
            Assert.Equal(1000m, (await Bc.RowsAsync(server))[0].Balance);

            // branches from raw SQL, then SelectMany(b => b.Accounts): the account's own columns come from the target row
            server.Log.Clear();
            n = await db
                .Branches.FromSql($"SELECT * FROM \"Branches\" WHERE \"Name\" = 'west'")
                .SelectMany(b => b.Accounts)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, a => a.Balance + 1), Ct);
            Assert.Equal(2, n);
            var rows = await Bc.RowsAsync(server);
            Assert.Equal(201m, rows[1].Balance);
            Assert.Equal(501m, rows[4].Balance);
        });
    }

    // A4 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A4_a_second_execution_reuses_the_text_and_an_unneeded_OrderBy_is_dropped()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            await Bc.SeedAsync(db);
            string[] texts = [];
            foreach ((string owner, decimal factor, string note) in new[] { ("ann", 2m, "one"), ("bob", 3m, "two") })
            {
                server.Log.Clear();
                int n = await db
                    .Accounts.Where(a => a.Owner == owner)
                    .ExecuteUpdateAsync(
                        u => u.SetProperty(a => a.Balance, a => a.Balance * factor).SetProperty(a => a.Note, "const-" + note),
                        Ct
                    );
                Assert.Equal(1, n);
                texts = [.. texts, Bc.One(Bc.Writes(server), "UPDATE")];
            }
            Assert.Equal(texts[0], texts[1]);
            Assert.DoesNotContain("const-", texts[1]);
            Assert.Equal("const-two", (await Bc.RowsAsync(server))[1].Note);

            server.Log.Clear();
            await db.Accounts.OrderBy(a => a.Owner).Where(a => a.Owner == "cy").ExecuteDeleteAsync(Ct);
            Assert.DoesNotContain("ORDER BY", Bc.One(Bc.Writes(server), "DELETE"));
        });
    }

    // A5 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A5_refusals_happen_before_any_io()
    {
        await using PostgresSource dead = RqNoIo.Dead();
        BcDb db = RqNoIo.Open<BcDb>(dead, o => new BcDb(o));
        BcDb foreign = RqNoIo.Open<BcDb>(dead, o => new BcDb(o));

        async Task<Exception> Refused(Func<Task> run) => await RqNoIo.FailsBeforeIo(run);

        void NotSupported(Exception e) => Assert.IsType<NotSupportedException>(e);

        NotSupported(await Refused(() => db.Accounts.Select(a => a.Id).ExecuteDeleteAsync(Ct)));
        NotSupported(await Refused(() => db.Accounts.Select(a => new { a.Id }).ExecuteDeleteAsync(Ct)));
        NotSupported(await Refused(() => db.Accounts.GroupBy(a => a.Status).Select(g => g.Key).ExecuteDeleteAsync(Ct)));
        NotSupported(await Refused(() => db.Database.SqlQuery<int>($"SELECT 1").ExecuteDeleteAsync(Ct)));
        NotSupported(await Refused(() => db.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.Branch, (BcBranch?)null), Ct)));
        NotSupported(await Refused(() => db.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.Branch!.Name, "x"), Ct)));
        NotSupported(
            await Refused(() => db.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.Owner.ToUpperInvariant(), "x"), Ct))
        );
        // keyless in a query that needs the keyed form
        NotSupported(await Refused(() => db.AuditLines.OrderBy(l => l.Text).Take(1).ExecuteDeleteAsync(Ct)));

        Assert.IsType<InvalidOperationException>(await Refused(() => db.Accounts.ExecuteUpdateAsync(u => { }, Ct)));
        Assert.IsType<InvalidOperationException>(
            await Refused(() =>
                db.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.Note, "a").SetProperty(a => a.Note, "b"), Ct)
            )
        );
        Assert.IsType<InvalidOperationException>(
            await Refused(() => db.Documents.ExecuteUpdateAsync(u => u.SetProperty(d => d.Version, 1u), Ct))
        );
        Assert.IsType<ArgumentNullException>(await Refused(() => db.Accounts.ExecuteUpdateAsync(null!, Ct)));
        Assert.IsType<InvalidOperationException>(
            await Refused(() => db.Accounts.Where(a => foreign.Accounts.Any()).ExecuteDeleteAsync(Ct))
        );
    }

    [Fact]
    public async Task A5_keyless_with_a_plain_filter_updates_and_deletes_in_the_direct_form()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            await db.Database.ExecuteSqlAsync($"INSERT INTO \"AuditLines\" (\"Text\", \"Weight\") VALUES ('a', 1), ('b', 2)", Ct);
            server.Log.Clear();
            Assert.Equal(
                1,
                await db.AuditLines.Where(l => l.Text == "a").ExecuteUpdateAsync(u => u.SetProperty(l => l.Weight, 5), Ct)
            );
            Assert.DoesNotContain(" FROM (", Bc.One(Bc.Writes(server), "UPDATE"));
            Assert.Equal(1, await db.AuditLines.Where(l => l.Text == "b").ExecuteDeleteAsync(Ct));
            Assert.Equal(1, await db.AuditLines.CountAsync(Ct));
        });
    }
}

public sealed class BcShadow
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

public sealed class BcShadowDb(DbContextOptions<BcShadowDb> options) : DbContext(options)
{
    public DbSet<BcShadow> Shadows => Set<BcShadow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<BcShadow>().Property<int>("Rank");
}

internal static class BcSql
{
    public static string All(RqDb server) => string.Join("\n", server.Log.Sent());

    public static async Task<string?> XminAsync(RqDb server, int id) =>
        await server.TextAsync($"SELECT xmin::text FROM \"Documents\" WHERE \"Id\" = {id}");

    public static async Task<BcDocument> AddDocumentAsync(BcDb db, string title = "d", string? tag = null)
    {
        BcDocument d = new() { Title = title, Tag = tag };
        db.Documents.Add(d);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return d;
    }
}

public sealed class DataConcurrencyAcceptance
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A7 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A7_bulk_statements_leave_the_tracker_alone_run_in_transactions_and_surface_server_errors()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            await Bc.SeedAsync(db);
            BcAccount tracked = await db.Accounts.SingleAsync(a => a.Owner == "ann", Ct);
            await db.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, 1m), Ct);
            Assert.Equal(100m, tracked.Balance);
            Assert.Equal(EntityState.Unchanged, db.Entry(tracked).State);
            Assert.Equal(100m, db.Entry(tracked).OriginalValues.GetValue<decimal>("Balance"));
            await db.Entries.ExecuteDeleteAsync(Ct);
            await db.Accounts.Where(a => a.Owner == "bob").ExecuteDeleteAsync(Ct);
            Assert.Equal(EntityState.Unchanged, db.Entry(tracked).State);

            // inside a user transaction the statement sees and changes uncommitted rows, a rollback undoes it
            await using (IDbContextTransaction tx = await db.Database.BeginTransactionAsync(Ct))
            {
                db.Accounts.Add(new BcAccount { Owner = "tx", Balance = 5m });
                await db.SaveChangesAsync(Ct);
                Assert.Equal(
                    1,
                    await db.Accounts.Where(a => a.Owner == "tx").ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, 6m), Ct)
                );
                Assert.Equal(6m, await db.Accounts.Where(a => a.Owner == "tx").Select(a => a.Balance).SingleAsync(Ct));
                await tx.RollbackAsync(Ct);
            }
            Assert.Empty(await Bc.RowsAsync(server).ContinueWith(t => t.Result.Where(r => r.Owner == "tx"), Ct));

            // server refusals: 23502 NULL, 23505 unique, 23503 restrict; the transaction stays usable
            await server.ExecAsync("CREATE UNIQUE INDEX \"ux_owner\" ON \"Accounts\" (\"Owner\")");
            await using (IDbContextTransaction tx = await db.Database.BeginTransactionAsync(Ct))
            {
                DatabaseServerException e = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                    db.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.Owner, (string)null!), Ct)
                );
                Assert.Equal("23502", e.SqlState);
                e = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                    db.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.Owner, "same"), Ct)
                );
                Assert.Equal("23505", e.SqlState);
                db.Accounts.Add(new BcAccount { Owner = "after-error" });
                await db.SaveChangesAsync(Ct);
                await tx.CommitAsync(Ct);
            }
            Assert.Contains(await Bc.RowsAsync(server), r => r.Owner == "after-error");

            BcDocument parent = await BcSql.AddDocumentAsync(db, "parent");
            db.Documents.Add(new BcDocument { Title = "child", ReplacesId = parent.Id });
            await db.SaveChangesAsync(Ct);
            DatabaseServerException fk = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                db.Documents.Where(d => d.Title == "parent").ExecuteDeleteAsync(Ct)
            );
            Assert.Equal("23503", fk.SqlState);

            // a cascading delete removes the entries on the server
            BcAccount withEntries = new() { Owner = "cascade" };
            db.Accounts.Add(withEntries);
            await db.SaveChangesAsync(Ct);
            db.Entries.Add(
                new BcEntry
                {
                    AccountId = withEntries.Id,
                    Amount = 1m,
                    At = DateTime.UtcNow,
                }
            );
            await db.SaveChangesAsync(Ct);
            Assert.Equal(1, await db.Accounts.Where(a => a.Owner == "cascade").ExecuteDeleteAsync(Ct));
            Assert.Equal(0, await db.Entries.CountAsync(e => e.AccountId == withEntries.Id, Ct));
        });
    }

    // A8 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A8_bulk_updates_advance_the_row_version_but_not_an_application_token()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb writer = await Bc.CreateAsync(server);
            BcDocument seeded = await BcSql.AddDocumentAsync(writer);
            BcDb reader = Bc.Other(server);
            BcDocument read = await reader.Documents.SingleAsync(d => d.Id == seeded.Id, Ct);
            await writer.Documents.Where(d => d.Id == seeded.Id).ExecuteUpdateAsync(u => u.SetProperty(d => d.Title, "bulk"), Ct);
            read.Title = "mine";
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => reader.SaveChangesAsync(Ct));

            await BcSql.AddDocumentAsync(writer); // keep the helper used
            BcAccount[] accounts = await Bc.SeedAsync(writer);
            int v = (await Bc.RowsAsync(server)).First(r => r.Owner == "ann").Version;
            await writer.Accounts.Where(a => a.Owner == "ann").ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, 1m), Ct);
            Assert.Equal(v, (await Bc.RowsAsync(server)).First(r => r.Owner == "ann").Version);
            int id = accounts[0].Id;
            int stale = v + 5;
            Assert.Equal(
                0,
                await writer
                    .Accounts.Where(a => a.Id == id && a.Version == stale)
                    .ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, 2m), Ct)
            );
            Assert.Equal(
                1,
                await writer
                    .Accounts.Where(a => a.Id == id && a.Version == v)
                    .ExecuteUpdateAsync(u => u.SetProperty(a => a.Version, a => a.Version + 1), Ct)
            );
            Assert.Equal(v + 1, (await Bc.RowsAsync(server)).First(r => r.Owner == "ann").Version);
        });
    }

    // A9 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A9_guards_cancellation_and_logging()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            await Bc.SeedAsync(db);
            IAsyncEnumerator<BcAccount> stream = db.Accounts.AsAsyncEnumerable().GetAsyncEnumerator(Ct);
            Assert.True(await stream.MoveNextAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.Accounts.ExecuteDeleteAsync(Ct));
            await stream.DisposeAsync();

            using CancellationTokenSource cancelled = new();
            await cancelled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.Accounts.ExecuteDeleteAsync(cancelled.Token));

            // Information log: values hidden by default, shown under sensitive data logging
            server.Log.Clear();
            await db
                .Accounts.Where(a => a.Owner == "needle-owner")
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Note, "needle-note"), Ct);
            string[] info = server.Log.Lines(Darkraise.Logging.LogLevel.Information);
            Assert.Contains(info, l => l.Contains("UPDATE", StringComparison.Ordinal));
            Assert.DoesNotContain(info, l => l.Contains("needle", StringComparison.Ordinal));

            RqLog sensitiveLog = new();
            BcDb sensitive = new(
                new DbContextOptionsBuilder<BcDb>()
                    .UsePostgres(server.Source)
                    .UseLogger(sensitiveLog)
                    .EnableSensitiveDataLogging()
                    .Options
            );
            await sensitive
                .Accounts.Where(a => a.Owner == "needle-owner")
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Note, "needle-note"), Ct);
            Assert.Contains(
                sensitiveLog.Lines(Darkraise.Logging.LogLevel.Information),
                l => l.Contains("needle-note", StringComparison.Ordinal)
            );
            await sensitive.DisposeAsync();
        });
    }

    // A10 --------------------------------------------------------------------------------------------------------------

    public sealed class FluentToken
    {
        public int Id { get; set; }

        public string A { get; set; } = "";

        [ConcurrencyCheck]
        public string B { get; set; } = "";
    }

    [Fact]
    public async Task A10_tokens_are_marked_and_the_row_version_is_xmin_without_a_column()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            Assert.Equal("Id:NO,ReplacesId:YES,SeeAlsoId:YES,Tag:YES,Title:NO", await server.ColumnsAsync("Documents"));
            BcDocument d = await BcSql.AddDocumentAsync(db);
            Assert.NotEqual(0u, d.Version);
            d.Title = "changed";
            await db.SaveChangesAsync(Ct);
            Assert.Equal((await BcSql.XminAsync(server, d.Id)), d.Version.ToString());
            BcDb other = Bc.Other(server);
            Assert.Equal("changed", (await other.Documents.FindAsync([d.Id], Ct))!.Title);
        });
    }

    public sealed class TokenFluentModel : IRqModel
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<FluentToken>().Property(x => x.A).IsConcurrencyToken();
            modelBuilder.Entity<FluentToken>().Property(x => x.B).IsConcurrencyToken(false);
        }
    }

    [Fact]
    public async Task A10_IsConcurrencyToken_marks_and_clears_the_attribute_token_in_the_save_condition()
    {
        await RqDb.ForEachAsync(async server =>
        {
            RqModelDb<TokenFluentModel> db = server.Model<TokenFluentModel>();
            await db.Database.EnsureCreatedAsync(Ct);
            var e = db.Set<FluentToken>();
            FluentToken t = new() { A = "a", B = "b" };
            e.Add(t);
            await db.SaveChangesAsync(Ct);
            t.A = "a2";
            t.B = "b2";
            server.Log.Clear();
            await db.SaveChangesAsync(Ct);
            string sql = BcSql.All(server);
            Assert.Contains("\"A\" =", sql.Substring(sql.IndexOf("WHERE", StringComparison.Ordinal)));
            Assert.DoesNotContain("AND \"B\"", sql);
        });
    }

    // A11 --------------------------------------------------------------------------------------------------------------

    public sealed class RvBytes
    {
        public int Id { get; set; }

        public byte[] V { get; set; } = [];
    }

    public sealed class RvLong
    {
        public int Id { get; set; }

        public long V { get; set; }
    }

    public sealed class RvNullable
    {
        public int Id { get; set; }

        public uint? V { get; set; }
    }

    public sealed class RvTwo
    {
        public int Id { get; set; }

        public uint V { get; set; }

        public uint W { get; set; }
    }

    public sealed class RvOk
    {
        public int Id { get; set; }

        public uint V { get; set; }

        public string Name { get; set; } = "";
    }

    public sealed class TokenKeyless
    {
        public string Name { get; set; } = "";
    }

    public sealed class TokenJson
    {
        public int Id { get; set; }

        public string Doc { get; set; } = "";
    }

    public sealed class MBytes : IRqModel
    {
        public static void Configure(ModelBuilder mb) => mb.Entity<RvBytes>().Property(x => x.V).IsRowVersion();
    }

    public sealed class MLong : IRqModel
    {
        public static void Configure(ModelBuilder mb) => mb.Entity<RvLong>().Property(x => x.V).IsRowVersion();
    }

    public sealed class MNullable : IRqModel
    {
        public static void Configure(ModelBuilder mb) => mb.Entity<RvNullable>().Property(x => x.V).IsRowVersion();
    }

    public sealed class MTwo : IRqModel
    {
        public static void Configure(ModelBuilder mb)
        {
            mb.Entity<RvTwo>().Property(x => x.V).IsRowVersion();
            mb.Entity<RvTwo>().Property(x => x.W).IsRowVersion();
        }
    }

    public sealed class MIndex : IRqModel
    {
        public static void Configure(ModelBuilder mb)
        {
            mb.Entity<RvOk>().Property(x => x.V).IsRowVersion();
            mb.Entity<RvOk>().HasIndex(x => x.V);
        }
    }

    public sealed class MColumnName : IRqModel
    {
        public static void Configure(ModelBuilder mb) => mb.Entity<RvOk>().Property(x => x.V).IsRowVersion().HasColumnName("v");
    }

    public sealed class MColumnType : IRqModel
    {
        public static void Configure(ModelBuilder mb) =>
            mb.Entity<RvOk>().Property(x => x.V).IsRowVersion().HasColumnType("bigint");
    }

    public sealed class MDefault : IRqModel
    {
        public static void Configure(ModelBuilder mb) =>
            mb.Entity<RvOk>().Property(x => x.V).IsRowVersion().HasDefaultValueSql("1");
    }

    public sealed class MKeyless : IRqModel
    {
        public static void Configure(ModelBuilder mb) =>
            mb.Entity<TokenKeyless>().HasNoKey().Property(x => x.Name).IsConcurrencyToken();
    }

    public sealed class MJson : IRqModel
    {
        public static void Configure(ModelBuilder mb) =>
            mb.Entity<TokenJson>().Property(x => x.Doc).HasColumnType("json").IsConcurrencyToken();
    }

    public sealed class MJsonb : IRqModel
    {
        public static void Configure(ModelBuilder mb) =>
            mb.Entity<TokenJson>().Property(x => x.Doc).HasColumnType("jsonb").IsConcurrencyToken();
    }

    [Fact]
    public async Task A11_invalid_row_versions_and_tokens_fail_the_model_build_with_a_named_fix()
    {
        foreach (
            Exception e in new[]
            {
                await RqModels.BuildFailureAsync<MBytes>(),
                await RqModels.BuildFailureAsync<MLong>(),
                await RqModels.BuildFailureAsync<MNullable>(),
            }
        )
        {
            Assert.IsType<InvalidOperationException>(e);
            Assert.Contains("uint", e.Message, StringComparison.Ordinal);
            Assert.Contains("xmin", e.Message, StringComparison.Ordinal);
        }
        Exception two = await RqModels.BuildFailureAsync<MTwo>();
        Assert.IsType<InvalidOperationException>(two);
        Assert.Contains("RvTwo", two.Message, StringComparison.Ordinal);
        foreach (
            Exception e in new[]
            {
                await RqModels.BuildFailureAsync<MIndex>(),
                await RqModels.BuildFailureAsync<MColumnName>(),
                await RqModels.BuildFailureAsync<MColumnType>(),
                await RqModels.BuildFailureAsync<MDefault>(),
                await RqModels.BuildFailureAsync<MKeyless>(),
                await RqModels.BuildFailureAsync<MJson>(),
            }
        )
        {
            Assert.IsType<InvalidOperationException>(e);
            Assert.Matches("Rv|Token", e.Message);
        }
        Exception json = await RqModels.BuildFailureAsync<MJson>();
        Assert.Contains("jsonb", json.Message, StringComparison.Ordinal);

        // a token on jsonb builds: the failure is then the dead server, not the model
        await using PostgresSource dead = RqNoIo.Dead();
        RqModelDb<MJsonb> ok = RqNoIo.Open<RqModelDb<MJsonb>>(dead, o => new RqModelDb<MJsonb>(o));
        Exception? e2 = await Record.ExceptionAsync(() => ok.Database.EnsureCreatedAsync(Ct));
        Assert.IsAssignableFrom<DatabaseException>(e2);
    }

    // A12 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A12_saves_check_the_original_token_values_in_the_where_clause()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            BcAccount[] seeded = await Bc.SeedAsync(db);
            BcAccount a = await db.Accounts.SingleAsync(x => x.Owner == "ann", Ct);
            a.Balance = 1m;
            a.Version = 7;
            server.Log.Clear();
            await db.SaveChangesAsync(Ct);
            string sql = BcSql.All(server);
            Assert.Contains("UPDATE \"Accounts\" SET", sql);
            Assert.Matches("WHERE \"Id\" = \\$\\d+ AND \"Version\" = \\$\\d+", sql);

            BcDocument d = await BcSql.AddDocumentAsync(db, "t", "tag");
            d.Title = "t2";
            server.Log.Clear();
            await db.SaveChangesAsync(Ct);
            sql = BcSql.All(server);
            Assert.Contains("\"xmin\" = $", sql);
            Assert.Contains("::text::xid", sql);
            Assert.Contains("\"Tag\" IS NOT DISTINCT FROM $", sql);
            Assert.Contains("RETURNING \"xmin\"::text::bigint", sql);
            db.Documents.Remove(d);
            server.Log.Clear();
            await db.SaveChangesAsync(Ct);
            sql = BcSql.All(server);
            Assert.Contains("DELETE FROM \"Documents\"", sql);
            Assert.Contains("::text::xid", sql);
            Assert.Contains("\"Tag\" IS NOT DISTINCT FROM $", sql);
            _ = seeded;
        });
    }

    // A13 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A13_a_stale_application_token_conflicts_and_writes_nothing()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb first = await Bc.CreateAsync(server);
            await Bc.SeedAsync(first);
            BcDb second = Bc.Other(server);
            BcAccount a1 = await first.Accounts.SingleAsync(a => a.Owner == "ann", Ct);
            BcAccount a2 = await second.Accounts.SingleAsync(a => a.Owner == "ann", Ct);
            BcAccount b2 = await second.Accounts.SingleAsync(a => a.Owner == "bob", Ct);
            a1.Balance = 111m;
            a1.Version += 1;
            await first.SaveChangesAsync(Ct);

            a2.Balance = 222m;
            b2.Balance = 333m;
            DbUpdateConcurrencyException e = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
                second.SaveChangesAsync(Ct)
            );
            Assert.Same(a2, e.Entries.Single().Entity);
            var rows = await Bc.RowsAsync(server);
            Assert.Equal(111m, rows.Single(r => r.Owner == "ann").Balance);
            Assert.Equal(200m, rows.Single(r => r.Owner == "bob").Balance); // the other entity was rolled back too
            Assert.Equal(EntityState.Modified, second.Entry(a2).State);
            Assert.Equal(222m, a2.Balance);

            // removed with a stale version conflicts the same way
            second.Accounts.Remove(a2);
            b2.Balance = 200m;
            second.Entry(b2).State = EntityState.Unchanged;
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(Ct));
            Assert.Contains(await Bc.RowsAsync(server), r => r.Owner == "ann");

            // inside a user transaction the transaction stays usable and its commit keeps earlier saves
            BcDb third = Bc.Other(server);
            BcAccount a3 = await third.Accounts.SingleAsync(a => a.Owner == "cy", Ct);
            BcAccount c3 = await third.Accounts.SingleAsync(a => a.Owner == "ed", Ct);
            await first.Accounts.Where(a => a.Owner == "cy").ExecuteUpdateAsync(u => u.SetProperty(a => a.Version, 40), Ct);
            await using IDbContextTransaction tx = await third.Database.BeginTransactionAsync(Ct);
            c3.Balance = 9m;
            await third.SaveChangesAsync(Ct);
            a3.Balance = 8m;
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => third.SaveChangesAsync(Ct));
            third.Entry(a3).State = EntityState.Unchanged;
            c3.Balance = 10m;
            await third.SaveChangesAsync(Ct);
            await tx.CommitAsync(Ct);
            Assert.Equal(10m, (await Bc.RowsAsync(server)).Single(r => r.Owner == "ed").Balance);
        });
    }

    // A14 / A15 --------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A14_the_row_version_equals_xmin_and_conflicts_across_contexts()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            BcDocument d = await BcSql.AddDocumentAsync(db);
            Assert.NotEqual(0u, d.Version);
            Assert.Equal(await BcSql.XminAsync(server, d.Id), d.Version.ToString());
            uint v0 = d.Version;
            d.Title = "u1";
            await db.SaveChangesAsync(Ct);
            Assert.NotEqual(v0, d.Version);
            d.Title = "u2";
            await db.SaveChangesAsync(Ct); // a second save by the context that just saved succeeds

            BcDb other = Bc.Other(server);
            BcDocument old = await other.Documents.SingleAsync(x => x.Id == d.Id, Ct);
            d.Title = "u3";
            await db.SaveChangesAsync(Ct);
            old.Title = "stale";
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => other.SaveChangesAsync(Ct));
            other.Entry(old).State = EntityState.Unchanged;
            other.Documents.Remove(old);
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => other.SaveChangesAsync(Ct));

            // two saves of one document inside one user transaction
            await using (IDbContextTransaction tx = await db.Database.BeginTransactionAsync(Ct))
            {
                d.Title = "t1";
                await db.SaveChangesAsync(Ct);
                d.Title = "t2";
                await db.SaveChangesAsync(Ct);
                await tx.CommitAsync(Ct);
            }

            // detached document
            BcDb third = Bc.Other(server);
            third.Documents.Update(
                new BcDocument
                {
                    Id = d.Id,
                    Title = "det",
                    Version = d.Version + 1000,
                }
            );
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => third.SaveChangesAsync(Ct));
            BcDb fourth = Bc.Other(server);
            fourth.Documents.Update(
                new BcDocument
                {
                    Id = d.Id,
                    Title = "det",
                    Version = d.Version,
                }
            );
            await fourth.SaveChangesAsync(Ct);
        });
    }

    [Fact]
    public async Task A15_a_nullable_token_compares_null_safely()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb a = await Bc.CreateAsync(server);
            BcDocument d = await BcSql.AddDocumentAsync(a, "n", null);
            BcDb b = Bc.Other(server);
            BcDocument bd = await b.Documents.SingleAsync(x => x.Id == d.Id, Ct);
            d.Title = "x";
            await a.SaveChangesAsync(Ct);
            // the version moved, so isolate the Tag with the tracking override: set the original version to the row's
            b.Entry(bd).OriginalValues["Version"] = (await a.Documents.AsNoTracking().SingleAsync(x => x.Id == d.Id, Ct)).Version;
            bd.Title = "y";
            await b.SaveChangesAsync(Ct); // Tag still NULL: saves

            BcDocument tagged = await BcSql.AddDocumentAsync(a, "t", "v");
            BcDb c = Bc.Other(server);
            BcDocument cd = await c.Documents.SingleAsync(x => x.Id == tagged.Id, Ct);
            await a.Documents.Where(x => x.Id == tagged.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Tag, (string?)null), Ct);
            cd.Title = "z";
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => c.SaveChangesAsync(Ct));
        });
    }

    // A16 / A17 --------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A16_the_row_version_is_queryable_as_xmin()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            BcDocument d = await BcSql.AddDocumentAsync(db);
            uint v = d.Version;
            server.Log.Clear();
            BcDocument found = await db.Documents.Where(x => x.Version == v).SingleAsync(Ct);
            Assert.Contains("::text::xid", BcSql.All(server));
            Assert.Equal(d.Id, found.Id);
            Assert.Equal(v, await db.Documents.Select(x => x.Version).SingleAsync(Ct));
            Assert.Equal(v, (await Bc.Other(server).Documents.FindAsync([d.Id], Ct))!.Version);
            Assert.Equal(v, (await Bc.Other(server).Documents.AsNoTracking().SingleAsync(Ct)).Version);
            Assert.Equal(
                v,
                (await db.Documents.FromSql($"SELECT *, xmin FROM \"Documents\"").AsNoTracking().SingleAsync(Ct)).Version
            );
            Exception? e = await Record.ExceptionAsync(() =>
                db.Documents.FromSql($"SELECT * FROM \"Documents\"").AsNoTracking().ToListAsync(Ct)
            );
            Assert.NotNull(e);
            Assert.Contains("xmin", e!.ToString(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task A17_a_conflict_message_names_the_type_and_tokens_and_hides_values_by_default()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb a = await Bc.CreateAsync(server);
            BcDocument d = await BcSql.AddDocumentAsync(a, "secret-title", "secret-tag-value");
            BcDb b = Bc.Other(server);
            BcDocument bd = await b.Documents.SingleAsync(x => x.Id == d.Id, Ct);
            d.Title = "other";
            await a.SaveChangesAsync(Ct);
            bd.Title = "mine";
            DbUpdateConcurrencyException e = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => b.SaveChangesAsync(Ct));
            Assert.Contains("BcDocument", e.Message, StringComparison.Ordinal);
            Assert.Contains("Version", e.Message, StringComparison.Ordinal);
            Assert.Contains("Tag", e.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("secret-tag-value", e.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(bd.Version.ToString(), e.Message.Replace("BcDocument", ""), StringComparison.Ordinal);
            Assert.DoesNotContain("Id = " + d.Id, e.Message, StringComparison.Ordinal);
        });
    }
}

public sealed class DataValuesAndSavepointsAcceptance
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(BcDb Db, BcAccount Ann)> SeededAsync(RqDb server)
    {
        BcDb db = await Bc.CreateAsync(server);
        await Bc.SeedAsync(db);
        BcAccount ann = await db.Accounts.SingleAsync(a => a.Owner == "ann", Ct);
        return (db, ann);
    }

    // A18 / A19 --------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A18_A19_values_views_are_live_name_lists_and_writes_mark_the_entry()
    {
        await RqDb.ForEachAsync(async server =>
        {
            (BcDb db, BcAccount ann) = await SeededAsync(server);
            var entry = db.Entry(ann);
            PropertyValues current = entry.CurrentValues;
            PropertyValues original = entry.OriginalValues;
            string[] names = [.. current.Properties];
            Assert.Contains("Id", names);
            Assert.Contains("Version", names);
            Assert.Contains("BranchId", names);
            Assert.DoesNotContain("Branch", names);
            Assert.DoesNotContain("Entries", names);
            foreach (string property in current.Properties)
                _ = current[property];

            ann.Balance = 55m;
            Assert.Equal(55m, current["Balance"]);
            Assert.Equal(100m, original["Balance"]);
            await entry.ReloadAsync(Ct);
            Assert.Equal(EntityState.Unchanged, entry.State);
            current["Balance"] = 66m;
            Assert.Equal(EntityState.Modified, entry.State);
            Assert.Equal(66m, ann.Balance);

            original["Version"] = 4;
            Assert.Equal(4, original.GetValue<int>("Version"));
            ann.Balance = 1m;
            server.Log.Clear();
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync(Ct)); // the row holds 0, not 4
            Assert.Matches("\"Version\" = \\$", BcSql.All(server));
            await entry.ReloadAsync(Ct);
            ann.Balance = 1m;
            await db.SaveChangesAsync(Ct);

            Assert.True(current.TryGetValue<decimal>("Balance", out decimal bal));
            Assert.Equal(1m, bal);
            Assert.False(current.TryGetValue<int>("Balance", out _));
            PropertyValues clone = current.Clone();
            ann.Balance = 2m;
            Assert.Equal(1m, clone["Balance"]);
            BcAccount copy = (BcAccount)current.ToObject();
            Assert.NotSame(ann, copy);
            Assert.Equal(2m, copy.Balance);
            Assert.Equal(EntityState.Detached, db.Entry(copy).State);

            current.SetValues(new Dictionary<string, object?> { ["Owner"] = "ann2", ["Unknown"] = 1 });
            Assert.Equal("ann2", ann.Owner);
            current.SetValues(clone);
            Assert.Equal(1m, ann.Balance);
        });
    }

    // A20 / A21 --------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A20_A21_setvalues_refusals_leave_values_unchanged()
    {
        await RqDb.ForEachAsync(async server =>
        {
            (BcDb db, BcAccount ann) = await SeededAsync(server);
            var entry = db.Entry(ann);
            BcAccount source = new()
            {
                Id = ann.Id,
                Owner = "src",
                Balance = 9m,
            };
            entry.CurrentValues.SetValues(source);
            Assert.Equal("src", ann.Owner);
            Assert.Throws<ArgumentException>(() => entry.CurrentValues.SetValues(new { Owner = "dto", Balance = 1m }));
            Assert.Throws<ArgumentException>(() => entry.CurrentValues.SetValues(new BcBranch()));
            Assert.Equal("src", ann.Owner);

            Assert.Throws<InvalidOperationException>(() => _ = entry.CurrentValues["NoSuch"]);
            Assert.Throws<InvalidOperationException>(() => entry.CurrentValues["NoSuch"] = 1);
            Assert.Throws<InvalidOperationException>(() => db.Entry(new BcAccount()).CurrentValues["Owner"] = "x");
            Assert.Throws<ArgumentException>(() => entry.CurrentValues["Balance"] = "not a decimal");
            Assert.Throws<InvalidOperationException>(() => entry.CurrentValues["Id"] = ann.Id + 1);
            Assert.Equal(9m, ann.Balance);
            Assert.Throws<ArgumentException>(() =>
                entry.CurrentValues.SetValues(db.Entry(new BcBranch { Name = "b" }).CurrentValues)
            );
            Assert.Throws<InvalidCastException>(() => entry.CurrentValues.GetValue<int>("Owner"));
            Assert.False(entry.CurrentValues.TryGetValue<int>("Owner", out _));

            BcAccount added = new() { Owner = "new" };
            db.Accounts.Add(added);
            Assert.Throws<InvalidOperationException>(() => db.Entry(added).OriginalValues["Owner"] = "x");
            Assert.Equal("new", added.Owner);

            // a SetValues one of whose values is refused changes nothing
            Assert.Throws<ArgumentException>(() =>
                entry.CurrentValues.SetValues(new Dictionary<string, object?> { ["Owner"] = "changed", ["Balance"] = "bad" })
            );
            Assert.Equal("src", ann.Owner);
        });
    }

    // A22 / A23 --------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A22_A23_database_values_and_reload()
    {
        await RqDb.ForEachAsync(async server =>
        {
            (BcDb db, BcAccount ann) = await SeededAsync(server);
            BcDb other = Bc.Other(server);
            await other.Accounts.Where(a => a.Owner == "ann").ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, 777m), Ct);
            ann.Note = "mine";
            var entry = db.Entry(ann);
            PropertyValues? row = await entry.GetDatabaseValuesAsync(Ct);
            Assert.Equal(777m, row!["Balance"]);
            Assert.Equal(100m, ann.Balance);
            Assert.Equal(EntityState.Modified, entry.State);

            await entry.ReloadAsync(Ct);
            Assert.Equal(777m, ann.Balance);
            Assert.Equal(EntityState.Unchanged, entry.State);
            Assert.Equal(777m, entry.OriginalValues["Balance"]);

            // re-pointing a branch
            BcAccount cy = await db.Accounts.Include(a => a.Branch).SingleAsync(a => a.Owner == "cy", Ct);
            BcBranch east = cy.Branch!;
            BcBranch west = await db.Branches.SingleAsync(b => b.Name == "west", Ct);
            await db.Branches.Include(b => b.Accounts).ToListAsync(Ct);
            await other.Accounts.Where(a => a.Owner == "cy").ExecuteUpdateAsync(u => u.SetProperty(a => a.BranchId, west.Id), Ct);
            await db.Entry(cy).ReloadAsync(Ct);
            Assert.Same(west, cy.Branch);
            Assert.Contains(cy, west.Accounts);
            Assert.DoesNotContain(cy, east.Accounts);

            // a removed entity whose row exists becomes Unchanged; a missing row detaches; an Added one stays Added
            db.Accounts.Remove(ann);
            await db.Entry(ann).ReloadAsync(Ct);
            Assert.Equal(EntityState.Unchanged, db.Entry(ann).State);
            BcAccount gone = await db.Accounts.SingleAsync(a => a.Owner == "ed", Ct);
            await other.Accounts.Where(a => a.Owner == "ed").ExecuteDeleteAsync(Ct);
            Assert.Null(await db.Entry(gone).GetDatabaseValuesAsync(Ct));
            await db.Entry(gone).ReloadAsync(Ct);
            Assert.Equal(EntityState.Detached, db.Entry(gone).State);
            BcAccount added = new() { Owner = "added" };
            db.Accounts.Add(added);
            await db.Entry(added).ReloadAsync(Ct);
            Assert.Equal(EntityState.Added, db.Entry(added).State);

            // inside a user transaction GetDatabaseValuesAsync reads uncommitted rows
            await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(Ct);
            await db.Accounts.Where(a => a.Owner == "bob").ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, 5m), Ct);
            BcAccount bob = await db.Accounts.AsNoTracking().SingleAsync(a => a.Owner == "bob", Ct);
            Assert.Equal(5m, bob.Balance);
            await tx.RollbackAsync(Ct);
        });
    }

    // A24 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A24_conflict_resolution_client_wins_database_wins_and_the_row_version_cannot_be_overwritten()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb a = await Bc.CreateAsync(server);
            BcDocument d = await BcSql.AddDocumentAsync(a, "orig", "t");
            BcDb b = Bc.Other(server);
            BcDocument bd = await b.Documents.SingleAsync(x => x.Id == d.Id, Ct);
            d.Title = "theirs";
            await a.SaveChangesAsync(Ct);

            // client wins
            bd.Title = "mine";
            DbUpdateConcurrencyException e = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => b.SaveChangesAsync(Ct));
            var entry = e.Entries.Single();
            PropertyValues database = (await entry.GetDatabaseValuesAsync(Ct))!;
            entry.OriginalValues.SetValues(database);
            Assert.Equal(database["Version"], bd.Version);
            await b.SaveChangesAsync(Ct);
            Assert.Equal("mine", await server.TextAsync($"SELECT \"Title\" FROM \"Documents\" WHERE \"Id\" = {d.Id}"));

            // database wins
            await a.Documents.Where(x => x.Id == d.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Title, "theirs2"), Ct);
            bd.Title = "mine2";
            e = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => b.SaveChangesAsync(Ct));
            await e.Entries.Single().ReloadAsync(Ct);
            await b.SaveChangesAsync(Ct);
            Assert.Equal("theirs2", await server.TextAsync($"SELECT \"Title\" FROM \"Documents\" WHERE \"Id\" = {d.Id}"));

            // merge, and the client-wins loop over every property of CurrentValues
            await a
                .Documents.Where(x => x.Id == d.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Title, "theirs3").SetProperty(x => x.Tag, "tag3"), Ct);
            bd.Title = "mine3";
            e = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => b.SaveChangesAsync(Ct));
            entry = e.Entries.Single();
            database = (await entry.GetDatabaseValuesAsync(Ct))!;
            entry.OriginalValues.SetValues(database);
            foreach (string property in entry.CurrentValues.Properties)
            {
                if (property == "Title")
                    continue;
                entry.CurrentValues[property] = database[property];
            }
            await b.SaveChangesAsync(Ct);
            Assert.Equal("mine3", await server.TextAsync($"SELECT \"Title\" FROM \"Documents\" WHERE \"Id\" = {d.Id}"));
            Assert.Equal("tag3", await server.TextAsync($"SELECT \"Tag\" FROM \"Documents\" WHERE \"Id\" = {d.Id}"));

            uint before = bd.Version;
            entry.CurrentValues["Version"] = before + 5;
            Assert.Equal(before, bd.Version);
            Assert.Throws<InvalidOperationException>(() => entry.Property("Version").CurrentValue = before + 5);
        });
    }

    // A25 / A26 / A27 / A28 / A29 --------------------------------------------------------------------------------------

    [Fact]
    public async Task A25_savepoints_roll_back_release_and_send_the_documented_texts()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(Ct);
            Assert.True(tx.SupportsSavepoints);
            db.Accounts.Add(new BcAccount { Owner = "before" });
            await db.SaveChangesAsync(Ct);
            server.Log.Clear();
            await tx.CreateSavepointAsync("a", Ct);
            Assert.Contains(
                server.Log.Sent(),
                t =>
                    t.EndsWith("SAVEPOINT \"a\"", StringComparison.Ordinal) && !t.StartsWith("ROLLBACK", StringComparison.Ordinal)
            );
            BcAccount x = new() { Owner = "after" };
            db.Accounts.Add(x);
            await db.SaveChangesAsync(Ct);
            server.Log.Clear();
            await tx.RollbackToSavepointAsync("a", Ct);
            Assert.Contains(server.Log.Sent(), t => t.EndsWith("ROLLBACK TO SAVEPOINT \"a\"", StringComparison.Ordinal));
            Assert.Equal(["before"], await db.Accounts.AsNoTracking().Select(a => a.Owner).ToListAsync(Ct));
            db.Entry(x).State = EntityState.Detached;
            await tx.RollbackToSavepointAsync("a", Ct); // a second rollback works
            server.Log.Clear();
            await tx.ReleaseSavepointAsync("a", Ct);
            Assert.Contains(server.Log.Sent(), t => t.EndsWith("RELEASE SAVEPOINT \"a\"", StringComparison.Ordinal));
            await Assert.ThrowsAsync<InvalidOperationException>(() => tx.RollbackToSavepointAsync("a", Ct));
            server.Log.Clear();
            await tx.CreateSavepointAsync("sp \"q", Ct);
            Assert.Contains(server.Log.Sent(), t => t.EndsWith("SAVEPOINT \"sp \"\"q\"", StringComparison.Ordinal));
            await tx.CommitAsync(Ct);
            Assert.Equal(["before"], await db.Accounts.AsNoTracking().Select(a => a.Owner).ToListAsync(Ct));
        });
    }

    [Fact]
    public async Task A26_rollback_to_a_savepoint_recovers_an_aborted_transaction()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            await using (IDbContextTransaction tx = await db.Database.BeginTransactionAsync(Ct))
            {
                db.Accounts.Add(new BcAccount { Owner = "kept" });
                await db.SaveChangesAsync(Ct);
                await tx.CreateSavepointAsync("a", Ct);
                await Assert.ThrowsAsync<DatabaseServerException>(() => db.Database.SqlQuery<int>($"SELECT 1/0").ToListAsync(Ct));
                DatabaseServerException e = await Assert.ThrowsAsync<DatabaseServerException>(() => db.Accounts.CountAsync(Ct));
                Assert.Equal("25P02", e.SqlState);
                DatabaseServerException release = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                    tx.ReleaseSavepointAsync("a", Ct)
                );
                Assert.Equal("25P02", release.SqlState);
                await tx.RollbackToSavepointAsync("a", Ct); // "a" is still held; recovers
                db.Accounts.Add(new BcAccount { Owner = "after-recovery" });
                await db.SaveChangesAsync(Ct);
                await tx.CommitAsync(Ct);
            }
            Assert.Equal(["after-recovery", "kept"], (await Bc.RowsAsync(server)).Select(r => r.Owner).Order());

            await using (IDbContextTransaction tx = await db.Database.BeginTransactionAsync(Ct))
            {
                await tx.CreateSavepointAsync("b", Ct);
                await Assert.ThrowsAsync<DatabaseServerException>(() => db.Database.SqlQuery<int>($"SELECT 1/0").ToListAsync(Ct));
                BcAccount aborted = new() { Owner = "in-aborted" };
                db.Accounts.Add(aborted);
                Exception save = await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync(Ct));
                Assert.Contains("25P02", save.ToString(), StringComparison.Ordinal);
                await tx.RollbackToSavepointAsync("b", Ct); // accepted although the save marked the transaction failed
                db.Entry(aborted).State = EntityState.Detached;
                db.Accounts.Add(new BcAccount { Owner = "second-recovery" });
                await db.SaveChangesAsync(Ct);
                await tx.CommitAsync(Ct);
            }
            Assert.Contains(await Bc.RowsAsync(server), r => r.Owner == "second-recovery");
            Assert.DoesNotContain(await Bc.RowsAsync(server), r => r.Owner == "in-aborted");
        });
    }

    [Fact]
    public async Task A27_a_save_rolled_back_by_a_savepoint_keeps_its_token_and_tracking()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            BcAccount acc = new() { Owner = "acc" };
            db.Accounts.Add(acc);
            BcDocument doc = new() { Title = "doc" };
            db.Documents.Add(doc);
            await db.SaveChangesAsync(Ct);
            await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(Ct);
            await tx.CreateSavepointAsync("a", Ct);
            BcAccount inserted = new() { Owner = "inserted" };
            db.Accounts.Add(inserted);
            acc.Version += 1;
            doc.Title = "doc2";
            await db.SaveChangesAsync(Ct);
            await tx.RollbackToSavepointAsync("a", Ct);
            Assert.Equal(EntityState.Unchanged, db.Entry(inserted).State);
            Assert.NotEqual(0, inserted.Id);

            // the next save in the transaction succeeds (no 3B001) but the updated entities carry the rolled-back token
            db.Entry(inserted).State = EntityState.Detached;
            acc.Balance = 1m;
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync(Ct));
            await db.Entry(acc).ReloadAsync(Ct);
            acc.Balance = 2m;
            await db.SaveChangesAsync(Ct);
            doc.Title = "doc3";
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync(Ct));
            await db.Entry(doc).ReloadAsync(Ct);
            doc.Title = "doc4";
            await db.SaveChangesAsync(Ct);
            await tx.CommitAsync(Ct);

            // with a save's release pending, CreateSavepointAsync sends the release and the savepoint in one round trip
            await using IDbContextTransaction tx2 = await db.Database.BeginTransactionAsync(Ct);
            acc.Balance = 3m;
            await db.SaveChangesAsync(Ct);
            server.Log.Clear();
            await tx2.CreateSavepointAsync("b", Ct);
            string[] sent = server.Log.Sent();
            Assert.Single(sent);
            Assert.Contains("RELEASE SAVEPOINT", sent[0], StringComparison.Ordinal);
            Assert.Contains("SAVEPOINT \"b\"", sent[0], StringComparison.Ordinal);
            await tx2.RollbackAsync(Ct);
        });
    }

    [Fact]
    public async Task A28_A29_savepoint_refusals_send_nothing_and_leave_the_transaction_usable()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(Ct);
            await tx.CreateSavepointAsync("a", Ct);
            await tx.CreateSavepointAsync("b", Ct);
            await tx.RollbackToSavepointAsync("a", Ct);
            server.Log.Clear();
            await Assert.ThrowsAsync<InvalidOperationException>(() => tx.RollbackToSavepointAsync("b", Ct)); // created after a rolled-back-to one
            await Assert.ThrowsAsync<InvalidOperationException>(() => tx.ReleaseSavepointAsync("b", Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => tx.ReleaseSavepointAsync("never", Ct));
            await Assert.ThrowsAsync<ArgumentNullException>(() => tx.CreateSavepointAsync(null!, Ct));
            await Assert.ThrowsAsync<ArgumentException>(() => tx.CreateSavepointAsync("", Ct));
            await Assert.ThrowsAsync<ArgumentException>(() => tx.CreateSavepointAsync("a\0b", Ct));
            await Assert.ThrowsAsync<ArgumentException>(() => tx.CreateSavepointAsync(new string('x', 64), Ct));
            await Assert.ThrowsAsync<ArgumentException>(() => tx.CreateSavepointAsync("darkraise_save_1", Ct));
            Assert.Empty(server.Log.Sent());
            db.Accounts.Add(new BcAccount { Owner = "usable" });
            await db.SaveChangesAsync(Ct);

            // the same name twice: a rollback reaches the newer, its release exposes the older
            await tx.CreateSavepointAsync("a", Ct);
            await tx.ReleaseSavepointAsync("a", Ct);
            await tx.RollbackToSavepointAsync("a", Ct);
            await tx.ReleaseSavepointAsync("a", Ct);
            await tx.CommitAsync(Ct);
            await Assert.ThrowsAsync<InvalidOperationException>(() => tx.CreateSavepointAsync("z", Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => tx.RollbackToSavepointAsync("a", Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => tx.ReleaseSavepointAsync("a", Ct));
        });
    }

    // A35 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A35_keyed_and_direct_statements_wait_for_a_locked_row_and_a_raw_root_loses_the_concurrent_change()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            await Bc.SeedAsync(db);
            decimal rate = 2m;
            string n = "east";

            async Task<decimal> Scenario(Func<Task<int>> statement)
            {
                await server.ExecAsync("UPDATE \"Accounts\" SET \"Balance\" = 100 WHERE \"Owner\" = 'ann'");
                await using DatabaseConnection second = await server.Source.OpenConnectionAsync(Ct);
                await second.CreateCommand("BEGIN").ExecuteAsync(Ct);
                await second
                    .CreateCommand("UPDATE \"Accounts\" SET \"Balance\" = \"Balance\" + 100 WHERE \"Owner\" = 'ann'")
                    .ExecuteAsync(Ct);
                Task<int> running = Task.Run(statement, Ct);
                for (int i = 0; i < 3000; i++)
                {
                    string? waiting = await server.TextAsync(
                        "SELECT count(*) FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND datname = current_database()"
                    );
                    if (waiting != "0")
                        break;
                    Assert.False(running.IsCompleted, "the statement finished without waiting for the lock");
                    await Task.Delay(10, Ct);
                }
                await second.CreateCommand("COMMIT").ExecuteAsync(Ct);
                await running;
                return decimal.Parse(
                    (await server.TextAsync("SELECT \"Balance\" FROM \"Accounts\" WHERE \"Owner\" = 'ann'"))!,
                    System.Globalization.CultureInfo.InvariantCulture
                );
            }

            BcDb keyedDb = Bc.Other(server);
            Assert.Equal(
                400m,
                await Scenario(() =>
                    keyedDb
                        .Accounts.Where(a => a.Branch!.Name == n && a.Owner == "ann")
                        .ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, a => a.Balance * a.Branch!.Rate), Ct)
                )
            );
            BcDb directDb = Bc.Other(server);
            Assert.Equal(
                400m,
                await Scenario(() =>
                    directDb
                        .Accounts.Where(a => a.Owner == "ann")
                        .ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, a => a.Balance * rate), Ct)
                )
            );
            BcDb rawDb = Bc.Other(server);
            Assert.Equal(
                200m,
                await Scenario(() =>
                    rawDb
                        .Accounts.FromSql($"SELECT * FROM \"Accounts\"")
                        .Where(a => a.Owner == "ann")
                        .ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, a => a.Balance * a.Branch!.Rate), Ct)
                )
            );
        });
    }

    // A37 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A37_a_repeatable_read_write_conflict_is_a_serialization_failure_not_a_concurrency_conflict()
    {
        await RqDb.ForEachAsync(async server =>
        {
            (BcDb db, BcAccount ann) = await SeededAsync(server);
            await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.RepeatableRead,
                Ct
            );
            Assert.Equal(100m, (await db.Accounts.AsNoTracking().SingleAsync(a => a.Owner == "ann", Ct)).Balance);
            BcDb other = Bc.Other(server);
            BcAccount theirs = await other.Accounts.SingleAsync(a => a.Owner == "ann", Ct);
            theirs.Balance = 1m;
            theirs.Version += 1;
            await other.SaveChangesAsync(Ct);
            ann.Balance = 2m;
            DbUpdateException e = await Assert.ThrowsAnyAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
            Assert.IsNotType<DbUpdateConcurrencyException>(e);
            DatabaseServerException cause = Assert.IsType<DatabaseServerException>(e.InnerException);
            Assert.Equal("40001", cause.SqlState);
            Assert.True(cause.IsTransient);
        });
    }
}

public sealed class DataRefusalMessagesAcceptance
{
    [Fact]
    public void A34_no_message_string_of_the_data_module_names_an_epic()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Darkraise", "Data")))
            dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var hits = new List<string>();
        foreach (
            string file in Directory.EnumerateFiles(
                Path.Combine(dir!, "src", "Darkraise", "Data"),
                "*.cs",
                SearchOption.AllDirectories
            )
        )
        {
            foreach (
                System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                    File.ReadAllText(file),
                    "\"(?:[^\"\\\\\\n]|\\\\.)*\""
                )
            )
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(m.Value, "\\b[Ee]pics?\\b"))
                    hits.Add(Path.GetFileName(file) + ": " + m.Value);
            }
        }
        Assert.Empty(hits);
    }
}

public sealed class BcNode
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    [ConcurrencyCheck]
    public int? ParentId { get; set; }

    public BcNode? Parent { get; set; }
}

public sealed class BcNodeDb(DbContextOptions<BcNodeDb> options) : DbContext(options)
{
    public DbSet<BcNode> Nodes => Set<BcNode>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<BcNode>().HasOne(n => n.Parent).WithMany().HasForeignKey(n => n.ParentId);
}

public sealed class DataBulkTailAcceptance
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A6 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A6_an_Include_before_a_bulk_delete_is_ignored_with_or_without_a_filter()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            await Bc.SeedAsync(db);
            var before = await Bc.RowsAsync(server);
            int entriesBefore = await db.Entries.CountAsync(Ct);
            Assert.Equal(4, entriesBefore);

            BcStatus plain = BcStatus.Frozen;
            server.Log.Clear();
            int plainCount = await db.Accounts.Where(a => a.Status == plain).ExecuteDeleteAsync(Ct);
            string plainText = Bc.One(Bc.Writes(server), "DELETE FROM \"Accounts\"");
            Assert.Equal(before.Count(r => r.Status == plain), plainCount);

            BcStatus included = BcStatus.Closed;
            server.Log.Clear();
            int includedCount = await db.Accounts.Include(a => a.Entries).Where(a => a.Status == included).ExecuteDeleteAsync(Ct);
            string includedText = Bc.One(Bc.Writes(server), "DELETE FROM \"Accounts\"");
            Assert.Single(Bc.Writes(server));
            Assert.Equal(plainText, includedText);
            Assert.Equal(before.Count(r => r.Status == included), includedCount);
            Assert.Equal(3, await db.Entries.CountAsync(Ct)); // the closed account's entry cascaded

            BcStatus filtered = BcStatus.Open;
            server.Log.Clear();
            int filteredCount = await db
                .Accounts.Include(a => a.Entries.Where(e => e.Amount > 6m).OrderBy(e => e.At).Take(1))
                .Where(a => a.Status == filtered)
                .ExecuteDeleteAsync(Ct);
            string filteredText = Bc.One(Bc.Writes(server), "DELETE FROM \"Accounts\"");
            Assert.Single(Bc.Writes(server));
            Assert.Equal(plainText, filteredText);
            Assert.Equal(before.Count(r => r.Status == filtered), filteredCount);
            Assert.Equal(0, await db.Entries.CountAsync(Ct));
            Assert.Equal(
                before.Where(r => r.Status != plain && r.Status != included && r.Status != filtered).Select(r => r.Owner),
                (await Bc.RowsAsync(server)).Select(r => r.Owner)
            );
        });
    }

    // A30 --------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A30_bulk_statements_with_sentinel_values_write_no_value_literal_and_only_model_identifiers()
    {
        string[] sentinels = ["Zq9-sentinel", "Zq9-note", "7777.5", "7778.25", "7777001", "7771", "7773", "2099", "7774"];
        HashSet<string> known =
        [
            "Branches",
            "Accounts",
            "Entries",
            "Documents",
            "Pairs",
            "AuditLines",
            "Id",
            "Name",
            "Rate",
            "Owner",
            "Balance",
            "Status",
            "Note",
            "BranchId",
            "Version",
            "AccountId",
            "Amount",
            "At",
            "Title",
            "Tag",
            "ReplacesId",
            "SeeAlsoId",
            "A",
            "B",
            "Val",
            "Text",
            "Weight",
        ];
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            await Bc.SeedAsync(db);
            string text = "Zq9-sentinel";
            string note = "Zq9-note";
            decimal factor = 7777.5m;
            decimal offset = 7778.25m;
            int number = 7777001;
            int skip = 7771;
            int take = 7773;
            BcStatus status = (BcStatus)7774;
            DateTime at = new(2099, 7, 7, 0, 0, 0, DateTimeKind.Utc);
            server.Log.Clear();

            await db
                .Accounts.Where(a => a.Owner == text && a.Balance > factor && a.Id != number && a.Status == status)
                .ExecuteUpdateAsync(
                    u => u.SetProperty(a => a.Note, note).SetProperty(a => a.Balance, a => a.Balance * offset),
                    Ct
                );
            await db
                .Accounts.Where(a => a.Branch!.Name == text)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, a => a.Balance * a.Branch!.Rate + offset), Ct);
            await db.Entries.Where(e => e.At < at && e.Amount > factor).ExecuteDeleteAsync(Ct);
            await db.Accounts.OrderBy(a => a.Id).Skip(skip).Take(take).ExecuteDeleteAsync(Ct);
            await db
                .Accounts.Where(a => a.Entries.Any(e => e.Amount > factor))
                .Distinct()
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Note, note), Ct);

            string[] writes = Bc.Writes(server);
            Assert.True(writes.Length >= 5, string.Join("\n", writes));
            foreach (string sql in writes)
            {
                foreach (string sentinel in sentinels)
                    Assert.False(sql.Contains(sentinel, StringComparison.Ordinal), $"the text holds {sentinel}: {sql}");
                string unquoted = System.Text.RegularExpressions.Regex.Replace(sql, "\"[^\"]*\"", " ");
                foreach (
                    System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                        unquoted,
                        "'(?:[^']|'')*'"
                    )
                )
                    Assert.True(m.Value is "''" or "'UTC'" or "'day'" or "'second'", $"string literal {m.Value}: {sql}");
                foreach (
                    System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                        System.Text.RegularExpressions.Regex.Replace(unquoted, "'(?:[^']|'')*'", " "),
                        @"(?<![\w$.])\d+(?:\.\d+)?(?![\w.])"
                    )
                )
                    Assert.True(m.Value is "0" or "1" or "2", $"number literal {m.Value}: {sql}");
                foreach (
                    System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(sql, "\"([^\"]*)\"")
                )
                {
                    string id = m.Groups[1].Value;
                    Assert.True(
                        known.Contains(id) || System.Text.RegularExpressions.Regex.IsMatch(id, "^(?:[tckv][0-9]+|rn|u|s)$"),
                        $"identifier {id}: {sql}"
                    );
                }
            }
        });
    }

    // A36 --------------------------------------------------------------------------------------------------------------

    private static async Task<int> RowCountAsync(RqDb server, string table) =>
        int.Parse(
            (await server.TextAsync($"SELECT count(*) FROM \"{table}\""))!,
            System.Globalization.CultureInfo.InvariantCulture
        );

    private static string Dump(RqDb server) => string.Join("\n", server.Log.Sent());

    [Fact]
    public async Task A36_document_cycles_save_without_a_conflict_and_the_fix_up_carries_the_token_conditions()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);

            // two new documents that name each other, added in one save
            BcDocument d1 = new() { Title = "d1" };
            BcDocument d2 = new() { Title = "d2" };
            db.Documents.AddRange(d1, d2);
            d1.Replaces = d2;
            d2.Replaces = d1;
            server.Log.Clear();
            await db.SaveChangesAsync(Ct);
            string sent = Dump(server);
            string fixUp = Assert.Single(
                server.Log.Sent(),
                t => t.StartsWith("UPDATE \"Documents\" SET \"ReplacesId\"", StringComparison.Ordinal)
            );
            Assert.Contains("\"xmin\" = $3::text::xid", fixUp);
            Assert.Contains("\"Tag\" IS NOT DISTINCT FROM $4", fixUp);
            Assert.Contains("RETURNING \"xmin\"::text::bigint", fixUp);
            Assert.True(d1.Id != 0 && d2.Id != 0, sent);
            Assert.Equal(
                d2.Id,
                (await server.TextAsync($"SELECT \"ReplacesId\" FROM \"Documents\" WHERE \"Id\" = {d1.Id}")) is { } r1
                    ? int.Parse(r1)
                    : -1
            );
            Assert.Equal(
                d1.Id,
                (await server.TextAsync($"SELECT \"ReplacesId\" FROM \"Documents\" WHERE \"Id\" = {d2.Id}")) is { } r2
                    ? int.Parse(r2)
                    : -1
            );
            // the entity holds the version the fix-up read back: a save of it right away conflicts with nothing
            foreach (BcDocument d in new[] { d1, d2 })
                Assert.Equal(
                    await BcSql.XminAsync(server, d.Id),
                    ((long)d.Version).ToString(System.Globalization.CultureInfo.InvariantCulture)
                );
            d1.Title = "d1b";
            await db.SaveChangesAsync(Ct);

            // a context that read one of them before another context changed it conflicts on the removal
            BcDb reader = Bc.Other(server);
            BcDocument seen1 = await reader.Documents.SingleAsync(d => d.Id == d1.Id, Ct);
            BcDocument seen2 = await reader.Documents.SingleAsync(d => d.Id == d2.Id, Ct);
            BcDb writer = Bc.Other(server);
            (await writer.Documents.SingleAsync(d => d.Id == d1.Id, Ct)).Title = "changed elsewhere";
            await writer.SaveChangesAsync(Ct);
            reader.Documents.RemoveRange(seen1, seen2);
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => reader.SaveChangesAsync(Ct));
            Assert.Equal(2, await RowCountAsync(server, "Documents"));

            // the same two removed by a context that holds their current rows: one fix-up, then the deletes
            BcDb remover = Bc.Other(server);
            BcDocument r1d = await remover.Documents.SingleAsync(d => d.Id == d1.Id, Ct);
            BcDocument r2d = await remover.Documents.SingleAsync(d => d.Id == d2.Id, Ct);
            remover.Documents.RemoveRange(r1d, r2d);
            server.Log.Clear();
            await remover.SaveChangesAsync(Ct);
            string[] trips = server.Log.Sent();
            string fix = Assert.Single(
                trips,
                t => t.Contains("UPDATE \"Documents\" SET \"ReplacesId\"", StringComparison.Ordinal)
            );
            Assert.Contains("\"xmin\" = $3::text::xid AND \"Tag\" IS NOT DISTINCT FROM $4 RETURNING \"xmin\"::text::bigint", fix);
            Assert.Contains(
                "DELETE FROM \"Documents\" WHERE \"Id\" = $1 AND \"xmin\" = $2::text::xid AND \"Tag\" IS NOT DISTINCT FROM $3",
                fix
            );
            Assert.Equal(0, await RowCountAsync(server, "Documents"));
        });
    }

    [Fact]
    public async Task A36_a_document_in_two_delete_cycles_is_removed_with_its_partners_in_one_save()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            BcDocument e1 = new() { Title = "e1" };
            BcDocument e2 = new() { Title = "e2" };
            BcDocument e3 = new() { Title = "e3" };
            db.Documents.AddRange(e1, e2, e3);
            await db.SaveChangesAsync(Ct);
            e1.Replaces = e2;
            e2.Replaces = e1;
            e1.SeeAlso = e3;
            e3.SeeAlso = e1;
            await db.SaveChangesAsync(Ct);

            server.Log.Clear();
            db.Documents.RemoveRange(e1, e2, e3);
            await db.SaveChangesAsync(Ct);
            string[] sent = server.Log.Sent();
            string all = string.Join("\n", sent);
            Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(all, "UPDATE \"Documents\" SET \"ReplacesId\""));
            Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(all, "UPDATE \"Documents\" SET \"SeeAlsoId\""));
            Assert.Equal(3, System.Text.RegularExpressions.Regex.Count(all, "DELETE FROM \"Documents\""));
            // the three commands of e1's row travel in one round trip, each after the first on the version the one before read back
            string trip = Assert.Single(
                sent,
                t =>
                    t.Contains("SET \"ReplacesId\"", StringComparison.Ordinal)
                    && t.Contains("SET \"SeeAlsoId\"", StringComparison.Ordinal)
            );
            Assert.True(
                trip.IndexOf("SET \"ReplacesId\"", StringComparison.Ordinal)
                    < trip.IndexOf("SET \"SeeAlsoId\"", StringComparison.Ordinal)
                    && trip.IndexOf("SET \"SeeAlsoId\"", StringComparison.Ordinal)
                        < trip.IndexOf("DELETE FROM", StringComparison.Ordinal),
                trip
            );
            Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(trip, "RETURNING \"xmin\"::text::bigint"));
            Assert.Equal(0, await RowCountAsync(server, "Documents"));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A36_a_foreign_key_that_is_a_token_sends_the_original_and_the_read_back_keys(bool chained)
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcNodeDb Open() =>
                new(
                    new DbContextOptionsBuilder<BcNodeDb>()
                        .UsePostgres(server.Source, o => o.UseChainedSaves(chained))
                        .UseLogger(server.Log)
                        .EnableSensitiveDataLogging()
                        .Options
                );
            await using BcNodeDb db = Open();
            Assert.True(await db.Database.EnsureCreatedAsync(Ct));

            // insert cycle: the insert writes NULL, the fix-up after it sends NULL in its condition
            BcNode n1 = new() { Title = "n1" };
            BcNode n2 = new() { Title = "n2" };
            db.Nodes.AddRange(n1, n2);
            n1.Parent = n2;
            n2.Parent = n1;
            server.Log.Clear();
            await db.SaveChangesAsync(Ct);
            string all = Dump(server);
            Assert.Contains("INSERT INTO \"Nodes\"", all);
            Assert.Contains("[Parameters: $1=NULL, $2='n1'", all);
            Assert.Matches(
                "UPDATE \"Nodes\" SET \"ParentId\" = \\$1 WHERE \"Id\" = \\$2 AND \"ParentId\" IS NOT DISTINCT FROM \\$3 \\[Parameters: \\$1=(\\d+), \\$2=(\\d+), \\$3=NULL\\]",
                all
            );
            Assert.Equal(n2.Id, n1.ParentId);
            Assert.Equal(n1.Id, n2.ParentId);

            // delete cycle: the fix-up sends the original key in its condition, the command after it sends NULL
            server.Log.Clear();
            db.Nodes.RemoveRange(n1, n2);
            await db.SaveChangesAsync(Ct);
            all = Dump(server);
            var fix = System.Text.RegularExpressions.Regex.Match(
                all,
                "UPDATE \"Nodes\" SET \"ParentId\" = \\$1 WHERE \"Id\" = \\$2 AND \"ParentId\" IS NOT DISTINCT FROM \\$3 \\[Parameters: \\$1=NULL, \\$2=(\\d+), \\$3=(\\d+)\\]"
            );
            Assert.True(fix.Success, all);
            string fixedId = fix.Groups[1].Value;
            Assert.Matches(
                "DELETE FROM \"Nodes\" WHERE \"Id\" = \\$1 AND \"ParentId\" IS NOT DISTINCT FROM \\$2 \\[Parameters: \\$1="
                    + fixedId
                    + ", \\$2=NULL\\]",
                all
            );
            Assert.True(fix.Index < all.IndexOf("[Parameters: $1=" + fixedId + ", $2=NULL]", StringComparison.Ordinal));
            Assert.Equal(0, await RowCountAsync(server, "Nodes"));

            // a tracked dependent re-pointed at a new principal with a generated key
            BcNode p1 = new() { Title = "p1" };
            BcNode c = new() { Title = "c", Parent = p1 };
            db.Nodes.AddRange(p1, c);
            await db.SaveChangesAsync(Ct);
            BcNode p2 = new() { Title = "p2" };
            db.Nodes.Add(p2);
            c.Parent = p2;
            server.Log.Clear();
            await db.SaveChangesAsync(Ct);
            all = Dump(server);
            Assert.NotEqual(0, p2.Id);
            Assert.Equal(p2.Id, c.ParentId);
            if (chained)
            {
                Assert.Contains(
                    "SET \"ParentId\" = (SELECT \"Id\" FROM \"c0\") WHERE \"Id\" = $3 AND \"ParentId\" IS NOT DISTINCT FROM $4",
                    all
                );
                Assert.Contains($"$3={c.Id}, $4={p1.Id}]", all);
            }
            else
            {
                Assert.Contains(
                    "UPDATE \"Nodes\" SET \"ParentId\" = $1 WHERE \"Id\" = $2 AND \"ParentId\" IS NOT DISTINCT FROM $3",
                    all
                );
                Assert.Contains($"[Parameters: $1={p2.Id}, $2={c.Id}, $3={p1.Id}]", all);
            }
            Assert.Equal(
                p2.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                await server.TextAsync($"SELECT \"ParentId\" FROM \"Nodes\" WHERE \"Id\" = {c.Id}")
            );
        });
    }

    // A38 --------------------------------------------------------------------------------------------------------------

    /// <summary>Forwards a connection to the announced server and, once armed, ends it right after the next client write is sent on.</summary>
    private sealed class DropProxy : IAsyncDisposable
    {
        private readonly System.Net.Sockets.TcpListener listener = new(System.Net.IPAddress.Loopback, 0);
        private readonly string host;
        private readonly int port;
        private readonly CancellationTokenSource stop = new();
        private readonly Task accepting;
        private volatile bool armed;

        public DropProxy(string host, int port)
        {
            this.host = host;
            this.port = port;
            listener.Start();
            accepting = AcceptAsync();
        }

        public int Port => ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;

        public void Arm() => armed = true;

        private async Task AcceptAsync()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    System.Net.Sockets.TcpClient client = await listener.AcceptTcpClientAsync(stop.Token);
                    _ = Task.Run(() => PumpAsync(client), stop.Token);
                }
            }
            catch (OperationCanceledException) { }
            // A listener stopped between two accepts refuses the next one as not listening before it looks at the token.
            catch (InvalidOperationException) when (stop.IsCancellationRequested) { }
        }

        private async Task PumpAsync(System.Net.Sockets.TcpClient client)
        {
            using System.Net.Sockets.TcpClient upstream = new();
            using (client)
            {
                await upstream.ConnectAsync(host, port, stop.Token);
                Stream c = client.GetStream();
                Stream u = upstream.GetStream();
                Task back = Task.Run(
                    async () =>
                    {
                        try
                        {
                            await u.CopyToAsync(c, stop.Token);
                        }
                        catch (Exception) { }
                    },
                    stop.Token
                );
                byte[] buffer = new byte[16384];
                try
                {
                    while (true)
                    {
                        int n = await c.ReadAsync(buffer, stop.Token);
                        if (n == 0)
                            break;
                        await u.WriteAsync(buffer.AsMemory(0, n), stop.Token);
                        await u.FlushAsync(stop.Token);
                        if (armed)
                        {
                            armed = false;
                            client.Client.Close(); // the client never reads the answer; the server still receives the command
                            await Task.Delay(300, stop.Token);
                            break;
                        }
                    }
                }
                catch (Exception) { }
                client.Client.Close();
                upstream.Client.Close();
                await back;
            }
        }

        public async ValueTask DisposeAsync()
        {
            await stop.CancelAsync();
            listener.Stop();
            await accepting;
            stop.Dispose();
        }
    }

    private static async Task WithBrokenConnectionAsync(RqDb server, Func<BcDb, DropProxy, Task> body)
    {
        DatabaseServer announced = DatabaseServers.FromEnvironment().Servers.Single(s => s.Id == server.ServerId);
        string database = (await server.TextAsync("SELECT current_database()"))!;
        PostgresSourceOptions options = PostgresServers.Options(announced);
        await using DropProxy proxy = new(options.Host!, options.Port);
        options.Port = proxy.Port;
        options.Database = database;
        options.Pooling = false;
        await using PostgresSource source = new(options);
        await using BcDb db = new(new DbContextOptionsBuilder<BcDb>().UsePostgres(source).UseLogger(server.Log).Options);
        await body(db, proxy);
    }

    [Fact]
    public async Task A38_a_rollback_whose_answer_is_not_read_drops_the_newer_names_and_keeps_its_own()
    {
        await RqDb.ForEachAsync(async server =>
        {
            await WithBrokenConnectionAsync(
                server,
                async (db, proxy) =>
                {
                    IDbContextTransaction tx = await db.Database.BeginTransactionAsync(Ct);
                    await tx.CreateSavepointAsync("a", Ct);
                    await tx.CreateSavepointAsync("b", Ct);
                    proxy.Arm();
                    Exception? first = await Record.ExceptionAsync(() => tx.RollbackToSavepointAsync("a", Ct));
                    Assert.IsAssignableFrom<DatabaseException>(first); // the connection ended after the send: not a refusal before I/O

                    // "b" was created after "a": dropped, so a call naming it is refused with nothing sent
                    server.Log.Clear();
                    await Assert.ThrowsAsync<InvalidOperationException>(() => tx.RollbackToSavepointAsync("b", Ct));
                    await Assert.ThrowsAsync<InvalidOperationException>(() => tx.ReleaseSavepointAsync("b", Ct));
                    Assert.Empty(server.Log.Sent());
                    // "a" is kept: a call naming it is not refused as unknown; it reaches the broken connection
                    Exception? again = await Record.ExceptionAsync(() => tx.RollbackToSavepointAsync("a", Ct));
                    Assert.IsAssignableFrom<DatabaseException>(again);
                    await Record.ExceptionAsync(() => tx.DisposeAsync().AsTask()); // the rollback on the dead connection throws
                }
            );
        });
    }

    [Fact]
    public async Task A38_a_release_whose_answer_is_not_read_drops_its_name_and_the_newer_ones()
    {
        await RqDb.ForEachAsync(async server =>
        {
            await WithBrokenConnectionAsync(
                server,
                async (db, proxy) =>
                {
                    IDbContextTransaction tx = await db.Database.BeginTransactionAsync(Ct);
                    await tx.CreateSavepointAsync("a", Ct);
                    await tx.CreateSavepointAsync("b", Ct);
                    proxy.Arm();
                    Exception? first = await Record.ExceptionAsync(() => tx.ReleaseSavepointAsync("a", Ct));
                    Assert.IsAssignableFrom<DatabaseException>(first);

                    server.Log.Clear();
                    await Assert.ThrowsAsync<InvalidOperationException>(() => tx.RollbackToSavepointAsync("a", Ct));
                    await Assert.ThrowsAsync<InvalidOperationException>(() => tx.ReleaseSavepointAsync("a", Ct));
                    await Assert.ThrowsAsync<InvalidOperationException>(() => tx.RollbackToSavepointAsync("b", Ct));
                    await Assert.ThrowsAsync<InvalidOperationException>(() => tx.ReleaseSavepointAsync("b", Ct));
                    Assert.Empty(server.Log.Sent());
                    await Record.ExceptionAsync(() => tx.DisposeAsync().AsTask());
                }
            );
        });
    }

    [Fact]
    public async Task A38_a_call_the_server_answers_with_an_error_changes_no_bookkeeping_and_a_failed_create_holds_no_name()
    {
        await RqDb.ForEachAsync(async server =>
        {
            BcDb db = await Bc.CreateAsync(server);
            await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(Ct);
            await tx.CreateSavepointAsync("a", Ct);
            await tx.CreateSavepointAsync("b", Ct);
            // a failed query aborts the transaction: every later command answers SQLSTATE 25P02
            await Assert.ThrowsAsync<DatabaseServerException>(() =>
                db.Database.SqlQueryRaw<int>("SELECT 1/0 AS \"Value\"").ToListAsync(Ct)
            );

            DatabaseServerException release = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                tx.ReleaseSavepointAsync("b", Ct)
            );
            Assert.Equal("25P02", release.SqlState);
            DatabaseServerException create = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                tx.CreateSavepointAsync("c", Ct)
            );
            Assert.Equal("25P02", create.SqlState);

            // "b" is still held (the release did not run) and "c" is not held
            server.Log.Clear();
            await Assert.ThrowsAsync<InvalidOperationException>(() => tx.RollbackToSavepointAsync("c", Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => tx.ReleaseSavepointAsync("c", Ct));
            Assert.Empty(server.Log.Sent());
            await tx.RollbackToSavepointAsync("b", Ct); // accepted: it is held, and it recovers the transaction
            db.Accounts.Add(new BcAccount { Owner = "recovered" });
            await db.SaveChangesAsync(Ct);
            await tx.ReleaseSavepointAsync("b", Ct);
            await tx.ReleaseSavepointAsync("a", Ct);
            await tx.CommitAsync(Ct);
            Assert.Contains(await Bc.RowsAsync(server), r => r.Owner == "recovered");
        });
    }
}
