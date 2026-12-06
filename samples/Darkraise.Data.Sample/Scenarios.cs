using System.Globalization;
using Darkraise.Data.ChangeTracking;

namespace Darkraise.Data.Sample;

/// <summary>The sample's scenarios, in order; each checks its own result and throws <see cref="ScenarioFailure"/>.</summary>
internal sealed class Scenarios(Contexts contexts)
{
    public const string Cleanup = "cleanup";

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
        [("schema", SchemaAsync), ("create", CreateAsync), ("read", ReadAsync), (Cleanup, CleanupAsync)];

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
            AddedAt = new DateTimeOffset(2026, 1, day, 9, 30, 15, 250, 125 * day, TimeSpan.Zero),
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
