using System.Globalization;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Sample;

/// <summary>The sample's scenarios, in order; each checks its own result and throws <see cref="ScenarioFailure"/>.</summary>
internal sealed class Scenarios(Contexts contexts, Provider provider)
{
    public const string Cleanup = "cleanup";

    private const string UpdatedIsbn = "9780000000011";
    private const decimal UpdatedPrice = 21.00m;
    private const string RenamedMember = "Hugo Tanaka-Berg";
    private const string DeletedIsbn = "9780000000066";

    /// <summary>The seeded books: fixed literals, times in whole microseconds at offset zero.</summary>
    public static readonly IReadOnlyList<Book> SeedBooks =
    [
        NewBook("9780000000011", "The Lantern Keeper", "Ada Morrow", new(2019, 3, 14), 18.50m, Genre.Fiction, true, 1),
        NewBook("9780000000028", "Salt and Iron", "Ben Okafor", new(2021, 7, 2), 22.00m, Genre.Fiction, false, 2),
        NewBook("9780000000035", "A History of Canals", "Clara Voss", new(2015, 11, 20), 35.75m, Genre.History, true, 3),
        NewBook("9780000000042", "The Long Winter of 1709", "Dmitri Hale", new(2018, 1, 9), 27.40m, Genre.History, true, 4),
        NewBook("9780000000059", "Small Worlds", "Elena Ruiz", new(2022, 5, 30), 31.25m, Genre.Science, true, 5),
        NewBook("9780000000066", "Counting the Stars", "Farid Nasser", new(2020, 9, 17), 19.99m, Genre.Science, false, 6),
    ];

    /// <summary>The seeded members; their keys are assigned here, by the client.</summary>
    public static readonly IReadOnlyList<Member> SeedMembers =
    [
        new()
        {
            Id = new Guid("5d0c6a8e-1f2b-4c3d-9e4f-000000000001"),
            Name = "Grace Lindqvist",
            Email = "grace@example.org",
            JoinedOn = new(2023, 2, 1),
        },
        new()
        {
            Id = new Guid("5d0c6a8e-1f2b-4c3d-9e4f-000000000002"),
            Name = "Hugo Tanaka",
            Email = "hugo@example.org",
            JoinedOn = new(2024, 6, 15),
        },
        new()
        {
            Id = new Guid("5d0c6a8e-1f2b-4c3d-9e4f-000000000003"),
            Name = "Iris Mbeki",
            Email = null,
            JoinedOn = new(2025, 10, 30),
        },
    ];

    public IReadOnlyList<(string Name, Func<CatalogueContext, Task> Run)> All =>
        [
            ("schema", SchemaAsync),
            ("create", CreateAsync),
            ("read", ReadAsync),
            ("query", QueryAsync),
            ("projection", ProjectionAsync),
            ("update", UpdateAsync),
            ("delete", DeleteAsync),
            ("raw-sql", RawSqlAsync),
            ("transaction", TransactionAsync),
            ("constraint", ConstraintAsync),
            (Cleanup, CleanupAsync),
        ];

    private static async Task SchemaAsync(CatalogueContext context)
    {
        // A database left by a killed run goes first.
        await context.Database.EnsureDeletedAsync();
        Equal(true, await context.Database.EnsureCreatedAsync(), "EnsureCreatedAsync");
    }

    private static async Task CreateAsync(CatalogueContext context)
    {
        Book[] books = [.. SeedBooks.Select(Copy)];
        Member[] members = [.. SeedMembers.Select(Copy)];
        context.Books.AddRange(books);
        context.Members.AddRange(members);
        int written = await context.SaveChangesAsync();

        Equal(books.Length + members.Length, written, "rows written");
        foreach (Book book in books)
        {
            if (book.Id <= 0)
                throw new ScenarioFailure($"a generated key for {book.Isbn}", book.Id.ToString(CultureInfo.InvariantCulture));
            Equal(EntityState.Unchanged, context.Entry(book).State, $"state of {book.Isbn}");
        }
        foreach (Member member in members)
            Equal(EntityState.Unchanged, context.Entry(member).State, $"state of {member.Name}");
    }

    private async Task ReadAsync(CatalogueContext context)
    {
        Book seeded = SeedBooks[2];
        Book? byIsbn = await context.Books.FirstOrDefaultAsync(book => book.Isbn == seeded.Isbn);
        if (byIsbn is null)
            throw new ScenarioFailure($"a book with ISBN {seeded.Isbn}", "none");
        Equal(Describe(seeded), Describe(byIsbn), "FirstOrDefaultAsync by ISBN");

        Book? first = await context.Books.FindAsync(byIsbn.Id);
        Book? second = await context.Books.FindAsync(byIsbn.Id);
        if (first is null || !ReferenceEquals(first, second) || !ReferenceEquals(first, byIsbn))
            throw new ScenarioFailure("one tracked instance for one key", "different instances");

        Book? other = await contexts.UseAsync(async fresh => await fresh.Books.FindAsync(byIsbn.Id));
        if (other is null || ReferenceEquals(other, first))
            throw new ScenarioFailure("a new instance from a second context", other is null ? "none" : "the same instance");
        Equal(byIsbn.Id, other.Id, "key read by a second context");
        Equal(Describe(seeded), Describe(other), "book read by a second context");
    }

    private static async Task QueryAsync(CatalogueContext context)
    {
        decimal limit = 30.00m;
        List<Book> cheap = await context
            .Books.Where(book => book.Price < limit)
            .OrderBy(book => book.Published)
            .ThenByDescending(book => book.Price)
            .ToListAsync();
        Equal(
            Isbns(
                SeedBooks.Where(book => book.Price < limit).OrderBy(book => book.Published).ThenByDescending(book => book.Price)
            ),
            Isbns(cheap),
            "Where with a captured variable, OrderBy and ThenByDescending"
        );

        List<Book> page = await context.Books.OrderBy(book => book.Published).Skip(1).Take(3).ToListAsync();
        Equal(Isbns(SeedBooks.OrderBy(book => book.Published).Skip(1).Take(3)), Isbns(page), "Skip and Take");

        Equal(
            SeedBooks.Count(book => book.Genre == Genre.History),
            await context.Books.CountAsync(book => book.Genre == Genre.History),
            "CountAsync"
        );
        Equal(SeedBooks.Any(book => book.Price > 100m), await context.Books.AnyAsync(book => book.Price > 100m), "AnyAsync");
        Equal(SeedBooks.Any(book => !book.InStock), await context.Books.AnyAsync(book => !book.InStock), "AnyAsync");
        Equal(SeedBooks.Sum(book => book.Price), await context.Books.SumAsync(book => book.Price), "SumAsync");

        List<Book> titled = await context
            .Books.Where(book => book.Title.StartsWith("The"))
            .OrderBy(book => book.Published)
            .ToListAsync();
        Equal(
            Isbns(
                SeedBooks.Where(book => book.Title.StartsWith("The", StringComparison.Ordinal)).OrderBy(book => book.Published)
            ),
            Isbns(titled),
            "StartsWith"
        );

        List<Book> untracked = await context.Books.AsNoTracking().OrderBy(book => book.Price).ToListAsync();
        Equal(
            string.Join(", ", SeedBooks.OrderBy(book => book.Price).Select(Describe)),
            string.Join(", ", untracked.Select(Describe)),
            "AsNoTracking"
        );
        foreach (Book book in untracked)
            Equal(EntityState.Detached, context.Entry(book).State, $"state of an untracked {book.Isbn}");
    }

    private static async Task ProjectionAsync(CatalogueContext context)
    {
        List<BookSummary> summaries = await context
            .Books.OrderBy(book => book.Price)
            .Select(book => new BookSummary(book.Title, book.Author, book.Price))
            .ToListAsync();
        List<BookSummary> expected =
        [
            .. SeedBooks.OrderBy(book => book.Price).Select(book => new BookSummary(book.Title, book.Author, book.Price)),
        ];
        Equal(string.Join(", ", expected), string.Join(", ", summaries), "Select into BookSummary");
    }

    private async Task UpdateAsync(CatalogueContext context)
    {
        Book book = await FindByIsbnAsync(context, UpdatedIsbn);
        book.Price = UpdatedPrice;
        Equal(1, await context.SaveChangesAsync(), "rows written for a tracked change");

        Member renamed = Copy(SeedMembers[1]);
        renamed.Name = RenamedMember;
        context.Members.Update(renamed);
        Equal(1, await context.SaveChangesAsync(), "rows written for Update of a detached member");

        (decimal price, string? name) = await contexts.UseAsync(async fresh =>
            ((await FindByIsbnAsync(fresh, UpdatedIsbn)).Price, (await fresh.Members.FindAsync(renamed.Id))?.Name)
        );
        Equal(UpdatedPrice, price, "price read back by a new context");
        Equal<string?>(RenamedMember, name, "name read back by a new context");
    }

    private static async Task DeleteAsync(CatalogueContext context)
    {
        context.Books.Remove(await FindByIsbnAsync(context, DeletedIsbn));
        Equal(1, await context.SaveChangesAsync(), "rows written for Remove");
        Equal(false, await context.Books.AnyAsync(book => book.Isbn == DeletedIsbn), "AnyAsync after Remove");
    }

    // Raw SQL is the provider's own text: PostgreSQL quotes identifiers with double quotes, MySQL with backticks and SQL
    // Server with brackets, where a boolean column is a bit.
    private async Task RawSqlAsync(CatalogueContext context)
    {
        Book[] remaining = [.. SeedBooks.Where(book => book.Isbn != DeletedIsbn)];

        var since = new DateOnly(2018, 1, 1);
        FormattableString sinceSql = provider switch
        {
            Provider.MySql => $"SELECT * FROM books WHERE `Published` >= {since}",
            Provider.SqlServer => $"SELECT * FROM books WHERE [Published] >= {since}",
            _ => $"SELECT * FROM books WHERE \"Published\" >= {since}",
        };
        List<Book> recent = await context
            .Books.FromSql(sinceSql)
            .Where(book => book.InStock)
            .OrderBy(book => book.Published)
            .ToListAsync();
        Equal(
            Isbns(remaining.Where(book => book.Published >= since && book.InStock).OrderBy(book => book.Published)),
            Isbns(recent),
            "FromSql composed with Where and OrderBy"
        );

        FormattableString countSql = provider switch
        {
            Provider.MySql => $"SELECT `Genre`, count(*) AS `Count` FROM books GROUP BY `Genre`",
            Provider.SqlServer => $"SELECT [Genre], count_big(*) AS [Count] FROM books GROUP BY [Genre]",
            _ => $"SELECT \"Genre\", count(*) AS \"Count\" FROM books GROUP BY \"Genre\"",
        };
        List<GenreCount> counts = await context.Database.SqlQuery<GenreCount>(countSql).ToListAsync();
        Equal(
            CountsText(remaining.GroupBy(book => book.Genre.ToString()).Select(group => (group.Key, (long)group.Count()))),
            CountsText(counts.Select(row => (row.Genre, row.Count))),
            "SqlQuery<GenreCount> as a set"
        );

        string genre = nameof(Genre.History);
        FormattableString updateSql = provider switch
        {
            Provider.MySql => $"UPDATE books SET `InStock` = false WHERE `Genre` = {genre}",
            Provider.SqlServer => $"UPDATE books SET [InStock] = 0 WHERE [Genre] = {genre}",
            _ => $"UPDATE books SET \"InStock\" = false WHERE \"Genre\" = {genre}",
        };
        int changed = await context.Database.ExecuteSqlAsync(updateSql);
        Equal(remaining.Count(book => book.Genre == Genre.History), changed, "rows ExecuteSqlAsync changed");
    }

    private async Task TransactionAsync(CatalogueContext context)
    {
        Book rolledBack = NewBook(
            "9780000000073",
            "The Unsent Letter",
            "Jonas Weir",
            new(2017, 4, 8),
            16.00m,
            Genre.Fiction,
            true,
            7
        );
        await using (IDbContextTransaction transaction = await context.Database.BeginTransactionAsync())
        {
            context.Books.Add(rolledBack);
            await context.SaveChangesAsync();
            await transaction.RollbackAsync();
        }
        Equal(
            false,
            await contexts.UseAsync(fresh => fresh.Books.AnyAsync(book => book.Isbn == rolledBack.Isbn)),
            "a rolled back row present"
        );

        Book committed = NewBook(
            "9780000000080",
            "Tides of the North Sea",
            "Kara Holm",
            new(2016, 8, 22),
            24.60m,
            Genre.History,
            true,
            8
        );
        await contexts.UseAsync(async other =>
        {
            IExecutionStrategy strategy = other.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using IDbContextTransaction transaction = await other.Database.BeginTransactionAsync();
                other.Books.Add(committed);
                await other.SaveChangesAsync();
                await transaction.CommitAsync();
            });
        });
        Equal(
            true,
            await contexts.UseAsync(fresh => fresh.Books.AnyAsync(book => book.Isbn == committed.Isbn)),
            "a committed row present"
        );
    }

    private async Task ConstraintAsync(CatalogueContext context)
    {
        // PostgreSQL names the unique violation itself; MySQL and SQL Server report every integrity violation as 23000, and
        // a duplicate in a unique index as error 1062 or 2601.
        (string state, int? number) = provider switch
        {
            Provider.MySql => ("23000", 1062),
            Provider.SqlServer => ("23000", 2601),
            _ => ("23505", (int?)null),
        };
        string expected =
            $"a unique violation (SQLSTATE {state}{(number is null ? "" : $", error {number}")}) for a duplicate ISBN";
        Book duplicate = Copy(SeedBooks[1]);
        context.Books.Add(duplicate);
        try
        {
            await context.SaveChangesAsync();
            throw new ScenarioFailure(expected, "the save succeeded");
        }
        catch (DbUpdateException failure)
            when (failure.InnerException is not DatabaseServerException found
                || found.SqlState != state
                || (number is not null && found.ErrorNumber != number)
            )
        {
            throw new ScenarioFailure(
                expected,
                failure.InnerException is DatabaseServerException server
                    ? $"SQLSTATE {server.SqlState}, error {server.ErrorNumber?.ToString(CultureInfo.InvariantCulture) ?? "none"}"
                    : failure.InnerException?.GetType().Name ?? "no server error"
            );
        }
        catch (DbUpdateException) { }
        Equal(EntityState.Added, context.Entry(duplicate).State, "state of the book the failed save left");

        context.Entry(duplicate).State = EntityState.Detached;
        Book valid = NewBook("9780000000097", "Notes on Rivers", "Lena Park", new(2014, 2, 11), 14.25m, Genre.Science, true, 9);
        context.Books.Add(valid);
        Equal(1, await context.SaveChangesAsync(), "rows written after the failed save");
        Equal(
            true,
            await contexts.UseAsync(fresh => fresh.Books.AnyAsync(book => book.Isbn == valid.Isbn)),
            "the valid book present"
        );
    }

    private static async Task CleanupAsync(CatalogueContext context)
    {
        Equal(true, await context.Database.EnsureDeletedAsync(), "EnsureDeletedAsync");
        Equal(false, await context.Database.EnsureDeletedAsync(), "a second EnsureDeletedAsync");
    }

    private static Book NewBook(
        string isbn,
        string title,
        string author,
        DateOnly published,
        decimal price,
        Genre genre,
        bool inStock,
        int day
    ) =>
        new()
        {
            Isbn = isbn,
            Title = title,
            Author = author,
            Published = published,
            Price = price,
            Genre = genre,
            InStock = inStock,
            AddedAt = new DateTimeOffset(2026, 1, day, 9, 30, 15, 250, 100 * day, TimeSpan.Zero),
        };

    private static Book Copy(Book book) =>
        new()
        {
            Isbn = book.Isbn,
            Title = book.Title,
            Author = book.Author,
            Published = book.Published,
            Price = book.Price,
            Genre = book.Genre,
            InStock = book.InStock,
            AddedAt = book.AddedAt,
        };

    private static Member Copy(Member member) =>
        new()
        {
            Id = member.Id,
            Name = member.Name,
            Email = member.Email,
            JoinedOn = member.JoinedOn,
        };

    private static async Task<Book> FindByIsbnAsync(CatalogueContext context, string isbn) =>
        await context.Books.FirstOrDefaultAsync(book => book.Isbn == isbn)
        ?? throw new ScenarioFailure($"a book with ISBN {isbn}", "none");

    private static string Isbns(IEnumerable<Book> books) => string.Join(", ", books.Select(book => book.Isbn));

    private static string CountsText(IEnumerable<(string Genre, long Count)> counts) =>
        string.Join(
            ", ",
            counts
                .Select(count => string.Create(CultureInfo.InvariantCulture, $"{count.Genre}={count.Count}"))
                .Order(StringComparer.Ordinal)
        );

    /// <summary>Every column but the generated key, so a book read back compares with its seed.</summary>
    private static string Describe(Book book) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{book.Isbn}|{book.Title}|{book.Author}|{book.Published:yyyy-MM-dd}|{book.Price:0.00}|{book.Genre}|{book.InStock}|{book.AddedAt:O}"
        );

    private static void Equal<T>(T expected, T read, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, read))
            throw new ScenarioFailure($"{what} {expected}", read?.ToString() ?? "null");
    }
}

/// <summary>A scenario's check that read something other than what it expected.</summary>
internal sealed class ScenarioFailure(string expected, string read) : Exception($"{expected} / {read}")
{
    public string Expected { get; } = expected;

    public string Read { get; } = read;
}
