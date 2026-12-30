using Darkraise.Documents.Kindle.Ion;
using static Darkraise.Documents.Kindle.Kfx.KfxSymbols;

namespace Darkraise.Documents.Kindle.Kfx;

/// <summary>What a KFX file tells about its book: by names that are texts, and in older files by the names of the format.</summary>
internal sealed class KfxMetadata
{
    private const int AsinLength = 10;

    private static readonly (int Name, string Key)[] s_old =
    [
        (KfxSymbols.Title, "title"),
        (KfxSymbols.Author, "author"),
        (KfxSymbols.Language, "language"),
        (KfxSymbols.Publisher, "publisher"),
        (KfxSymbols.Description, "description"),
        (IssueDate, "issue_date"),
        (Isbn, "ISBN"),
        (Asin, "ASIN"),
        (CoverImage, "cover_image"),
    ];

    private readonly List<(string Key, string Text)> _values = [];

    internal KfxMetadata(KfxContainer container)
    {
        var known = new HashSet<(string, string)>();
        foreach ((_, IonValue value) in container.All(BookMetadataPart))
        {
            foreach (IonValue entry in value[Categories].Items.SelectMany(category => category[MetadataPart].Items))
            {
                if (entry[Key].Text is { } key)
                    Add(key, entry[Value]);
            }
        }

        foreach ((_, IonValue value) in container.All(MetadataPart))
        {
            foreach ((int name, string key) in s_old)
                Add(key, value[name]);
        }

        void Add(string key, IonValue value)
        {
            string text = LooseXml.Clean(value.Text ?? container.NameOf(value.Symbol ?? -1) ?? "").Trim();
            if (text.Length > 0 && known.Add((key, text)))
                _values.Add((key, text));
        }
    }

    /// <summary>The name of the picture that is the cover.</summary>
    internal string? Cover => TextOf("cover_image");

    internal BookMetadata Read() =>
        new()
        {
            Title = TextOf("title"),
            Contributors = [.. TextsOf("author").Select(author => new BookContributor(author))],
            Languages = KfxStyle.LanguageOf(TextOf("language")) is { } language ? [language] : [],
            Identifiers = [.. ReadIdentifiers().DistinctBy(one => one.Value)],
            Description = TextOf("description"),
            Publisher = TextOf("publisher"),
            Published = TextOf("issue_date"),
        };

    private IEnumerable<BookIdentifier> ReadIdentifiers()
    {
        foreach (string isbn in TextsOf("ISBN"))
            yield return new BookIdentifier(isbn, "ISBN");
        // Programs that make such files write a number of their own there.
        foreach (string asin in TextsOf("ASIN").Where(asin => asin.Length == AsinLength || Guid.TryParse(asin, out _)))
            yield return new BookIdentifier(asin, asin.Length == AsinLength ? "ASIN" : "UUID");
        foreach (string identifier in TextsOf("identifier"))
            yield return new BookIdentifier(identifier);
    }

    private string? TextOf(string key) => TextsOf(key).FirstOrDefault();

    private IEnumerable<string> TextsOf(string key) => _values.Where(one => one.Key == key).Select(one => one.Text);
}
