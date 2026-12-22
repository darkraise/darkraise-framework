#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Globalization;
using Darkraise.Data.ChangeTracking;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// The Queries section's samples of src/Darkraise/Data/README.md: QueryDocumentationTests holds each README code block
// equal to the lines between its two markers, and a row of this class runs each sample against the server.
public static class ReadmeQueries
{
    // README:queries
    public sealed class Book
    {
        public int Id { get; set; }

        public string Title { get; set; } = "";

        public int Year { get; set; }

        public decimal? Price { get; set; }
    }

    public sealed class Library(DbContextOptions<Library> options) : DbContext(options)
    {
        public DbSet<Book> Books => Set<Book>();
    }

    public sealed record Listing(string Title, int Year);

    public static async Task<(
        List<Listing> Recent,
        int Priced,
        bool SameInstance,
        EntityState Untracked,
        List<string> Streamed
    )> SampleAsync(DbContextOptions<Library> options, CancellationToken cancellation)
    {
        await using var db = new Library(options);
        var dune = new Book
        {
            Title = "Dune",
            Year = 1965,
            Price = 9.5m,
        };
        db.Books.AddRange(
            dune,
            new Book { Title = "Neuromancer", Year = 1984 },
            new Book
            {
                Title = "Hyperion",
                Year = 1989,
                Price = 12m,
            }
        );
        await db.SaveChangesAsync(cancellation);

        int since = 1980;
        List<Listing> recent = await db
            .Books.Where(b => b.Year >= since) // since is sent as $1, never written into the SQL
            .OrderBy(b => b.Year)
            .Select(b => new Listing(b.Title, b.Year))
            .ToListAsync(cancellation); // [Listing(Neuromancer, 1984), Listing(Hyperion, 1989)]

        int priced = await db.Books.CountAsync(b => b.Price != null, cancellation); // 2

        Book first = await db.Books.SingleAsync(b => b.Title == "Dune", cancellation); // the tracked instance: first == dune
        Book copy = await db.Books.AsNoTracking().OrderBy(b => b.Year).FirstAsync(cancellation); // a new Dune, not tracked
        EntityState untracked = db.Entry(copy).State; // Detached

        List<string> streamed = [];
        await foreach (Book book in db.Books.OrderBy(b => b.Id).AsAsyncEnumerable().WithCancellation(cancellation))
            streamed.Add(book.Title); // the stream holds the context's connection until the loop ends
        return (recent, priced, ReferenceEquals(first, dune), untracked, streamed); // streamed: Dune, Neuromancer, Hyperion
    }

    // README:end

    public static async Task Query_sample(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "CREATE TABLE \"Books\" (\"Id\" serial PRIMARY KEY, \"Title\" text NOT NULL, "
                        + "\"Year\" integer NOT NULL, \"Price\" numeric(12,2))",
                    "CREATE TABLE `Books` (`Id` int AUTO_INCREMENT PRIMARY KEY, `Title` longtext NOT NULL, "
                        + "`Year` int NOT NULL, `Price` decimal(12,2))",
                    "CREATE TABLE [Books] ([Id] int IDENTITY PRIMARY KEY, [Title] nvarchar(max) NOT NULL, "
                        + "[Year] int NOT NULL, [Price] decimal(12,2))"
                ),
                cancellation
            )
            .ConfigureAwait(false);

        (List<Listing> recent, int priced, bool sameInstance, EntityState untracked, List<string> streamed) = await SampleAsync(
                scope.Options<Library>(),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(
            "Listing(Neuromancer, 1984), Listing(Hyperion, 1989)",
            string.Join(", ", recent.Select(Text)),
            "the recent books"
        );
        Check.Equal(2, priced, "the books with a price");
        Check.True(sameInstance, "a tracking query returns the instance the context tracks");
        Check.Equal(EntityState.Detached, untracked, "the state of an AsNoTracking result");
        Check.Equal("Dune, Neuromancer, Hyperion", string.Join(", ", streamed), "the streamed titles");
    }

    private static string Text(Listing listing) => $"Listing({listing.Title}, {listing.Year})";

    // README:grouping
    public sealed class Sale
    {
        public int Id { get; set; }

        public string Region { get; set; } = "";

        public DateTime SoldOn { get; set; } // timestamp with time zone: a UTC instant

        public decimal Amount { get; set; }
    }

    public sealed class Sales(DbContextOptions<Sales> options) : DbContext(options)
    {
        public DbSet<Sale> Rows => Set<Sale>();
    }

    public sealed record Month(int Year, int Number);

    public sealed record MonthTotal(int Year, int Month, decimal Total);

    public sealed record RegionTop(string Region, List<Sale> Top);

    public static async Task<(List<MonthTotal> Months, List<RegionTop> Tops)> GroupingSampleAsync(
        DbContextOptions<Sales> options,
        CancellationToken cancellation
    )
    {
        await using var db = new Sales(options);
        db.Rows.AddRange(
            new Sale
            {
                Region = "North",
                SoldOn = new DateTime(2026, 1, 5, 9, 0, 0, DateTimeKind.Utc),
                Amount = 40m,
            },
            new Sale
            {
                Region = "North",
                SoldOn = new DateTime(2026, 1, 20, 9, 0, 0, DateTimeKind.Utc),
                Amount = 70m,
            },
            new Sale
            {
                Region = "South",
                SoldOn = new DateTime(2026, 2, 3, 9, 0, 0, DateTimeKind.Utc),
                Amount = 30m,
            },
            new Sale
            {
                Region = "South",
                SoldOn = new DateTime(2026, 2, 9, 9, 0, 0, DateTimeKind.Utc),
                Amount = 90m,
            },
            new Sale
            {
                Region = "South",
                SoldOn = new DateTime(2026, 3, 1, 9, 0, 0, DateTimeKind.Utc),
                Amount = 15m,
            }
        );
        await db.SaveChangesAsync(cancellation);

        decimal floor = 100m;
        List<MonthTotal> months = await db
            .Rows.GroupBy(s => new Month(s.SoldOn.Year, s.SoldOn.Month)) // the year and month in UTC
            .Where(g => g.Sum(s => s.Amount) >= floor) // HAVING SUM("Amount") >= $1
            .Select(g => new MonthTotal(g.Key.Year, g.Key.Number, g.Sum(s => s.Amount)))
            .OrderBy(m => m.Month)
            .ToListAsync(cancellation); // [MonthTotal(2026, 1, 110), MonthTotal(2026, 2, 120)]

        List<RegionTop> tops = await db
            .Rows.GroupBy(s => s.Region)
            .Select(g => new RegionTop(g.Key, g.OrderByDescending(s => s.Amount).Take(2).ToList())) // ROW_NUMBER() per region
            .ToListAsync(cancellation); // North: 70, 40; South: 90, 30
        return (months, tops);
    }

    // README:end

    // README:subqueries
    public sealed class Author
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";

        public List<Novel> Novels { get; set; } = [];
    }

    public sealed class Novel
    {
        public int Id { get; set; }

        public string Title { get; set; } = "";

        public int Year { get; set; }

        public int AuthorId { get; set; }

        public Author Author { get; set; } = null!;
    }

    public sealed class Shelf(DbContextOptions<Shelf> options) : DbContext(options)
    {
        public DbSet<Author> Authors => Set<Author>();

        public DbSet<Novel> Novels => Set<Novel>();
    }

    public sealed record AuthorTitles(string Name, int Count, List<string> Titles);

    public static async Task<(List<string> Recent, List<AuthorTitles> Listed, List<string> Earlier)> SubqueriesSampleAsync(
        DbContextOptions<Shelf> options,
        CancellationToken cancellation
    )
    {
        await using var db = new Shelf(options);
        db.Authors.AddRange(
            new Author
            {
                Name = "Le Guin",
                Novels =
                [
                    new() { Title = "The Dispossessed", Year = 1974 },
                    new() { Title = "The Lathe of Heaven", Year = 1971 },
                ],
            },
            new Author { Name = "Gibson", Novels = [new() { Title = "Neuromancer", Year = 1984 }] },
            new Author { Name = "Banks" }
        );
        await db.SaveChangesAsync(cancellation);

        int after = 1980;
        List<string> recent = await db
            .Authors.Where(a => a.Novels.Any(n => n.Year > after)) // WHERE EXISTS (SELECT 1 FROM "Novel" ...)
            .Select(a => a.Name)
            .ToListAsync(cancellation); // [Gibson]

        List<AuthorTitles> listed = await db
            .Authors.OrderBy(a => a.Name)
            .Select(a => new AuthorTitles(
                a.Name,
                a.Novels.Count(), // a scalar subquery
                a.Novels.OrderBy(n => n.Year).Select(n => n.Title).ToList() // a LEFT JOIN in the same statement
            ))
            .ToListAsync(cancellation); // Banks 0 []; Gibson 1 [Neuromancer]; Le Guin 2 [The Lathe of Heaven, The Dispossessed]

        IQueryable<Novel> early = db.Novels.Where(n => n.Year < after); // captured: spliced into the statement below
        List<string> earlier = await db
            .Authors.Where(a => early.Any(n => n.AuthorId == a.Id))
            .Select(a => a.Name)
            .ToListAsync(cancellation); // [Le Guin]
        return (recent, listed, earlier);
    }

    // README:end

    // README:bulk
    public sealed class Ticket
    {
        public int Id { get; set; }

        public string Queue { get; set; } = "";

        public int Priority { get; set; }
    }

    public sealed class Desk(DbContextOptions<Desk> options) : DbContext(options)
    {
        public DbSet<Ticket> Tickets => Set<Ticket>();
    }

    public static async Task<(int Raised, int Moved, int Deleted)> BulkSampleAsync(
        DbContextOptions<Desk> options,
        CancellationToken cancellation
    )
    {
        await using var db = new Desk(options);
        db.Tickets.AddRange(
            new Ticket { Queue = "billing", Priority = 1 },
            new Ticket { Queue = "billing", Priority = 2 },
            new Ticket { Queue = "billing", Priority = 9 },
            new Ticket { Queue = "spam", Priority = 1 }
        );
        await db.SaveChangesAsync(cancellation);

        string queue = "billing";
        int urgent = 5;
        // Direct: UPDATE "Tickets" AS "t0" SET "Priority" = "t0"."Priority" + $1 WHERE "t0"."Queue" = $2 AND "t0"."Priority" < $3
        int raised = await db
            .Tickets.Where(t => t.Queue == queue && t.Priority < urgent)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.Priority, t => t.Priority + 1), cancellation); // 2 rows

        // Keyed, because the source is paged: UPDATE "Tickets" AS "u" SET "Queue" = $1
        // FROM (SELECT "t0"."Id" AS "k0" FROM "Tickets" AS "t0" ORDER BY … LIMIT $2) AS "s" WHERE "u"."Id" = "s"."k0"
        int moved = await db
            .Tickets.OrderByDescending(t => t.Priority)
            .ThenBy(t => t.Id)
            .Take(1)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.Queue, "escalated"), cancellation); // 1 row

        string junk = "spam";
        int deleted = await db.Tickets.Where(t => t.Queue == junk).ExecuteDeleteAsync(cancellation); // 1 row
        return (raised, moved, deleted); // the four tracked tickets still hold the values they were added with
    }

    // README:end

    public static async Task Grouping(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        DbContextOptions<Sales> options = scope.Options<Sales>();
        await using (var db = new Sales(options))
            await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);

        (List<MonthTotal> months, List<RegionTop> tops) = await GroupingSampleAsync(options, cancellation).ConfigureAwait(false);
        Check.True(
            months.SequenceEqual([new MonthTotal(2026, 1, 110m), new MonthTotal(2026, 2, 120m)]),
            "the months whose total reaches the floor, in month order"
        );
        Check.Equal(
            "North: 70, 40; South: 90, 30",
            string.Join(
                "; ",
                tops.OrderBy(t => t.Region, StringComparer.Ordinal)
                    .Select(t =>
                        $"{t.Region}: {string.Join(", ", t.Top.Select(s => s.Amount.ToString("0.##", CultureInfo.InvariantCulture)))}"
                    )
            ),
            "each region's two largest sales"
        );
    }

    public static async Task Subqueries(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        DbContextOptions<Shelf> options = scope.Options<Shelf>();
        await using (var db = new Shelf(options))
            await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);

        (List<string> recent, List<AuthorTitles> listed, List<string> earlier) = await SubqueriesSampleAsync(
                options,
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal("Gibson", string.Join(", ", recent), "the authors with a novel after 1980");
        Check.Equal(
            "Banks 0 []; Gibson 1 [Neuromancer]; Le Guin 2 [The Lathe of Heaven, The Dispossessed]",
            string.Join("; ", listed.Select(a => $"{a.Name} {a.Count} [{string.Join(", ", a.Titles)}]")),
            "each author's count and titles in year order"
        );
        Check.Equal("Le Guin", string.Join(", ", earlier), "the authors with a novel before 1980");
    }

    public static async Task Bulk(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        DbContextOptions<Desk> options = scope.Options<Desk>();
        await using (var db = new Desk(options))
            await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);

        (int raised, int moved, int deleted) = await BulkSampleAsync(options, cancellation).ConfigureAwait(false);
        Check.Equal((2, 1, 1), (raised, moved, deleted), "the three statements' row counts");
        await using var read = new Desk(options);
        List<Ticket> rows = await read.Tickets.AsNoTracking().OrderBy(t => t.Id).ToListAsync(cancellation).ConfigureAwait(false);
        Check.Equal(
            "billing 2, billing 3, escalated 9",
            string.Join(", ", rows.Select(t => $"{t.Queue} {t.Priority.ToString(CultureInfo.InvariantCulture)}")),
            "the rows after the two updates and the delete"
        );
    }
}
#endif
