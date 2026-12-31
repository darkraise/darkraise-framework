using System.Globalization;
using System.Xml.Linq;
using static Darkraise.Documents.FictionBook.FictionBookNames;

namespace Darkraise.Documents.FictionBook;

/// <summary>Reads and changes what the description of a FictionBook says.</summary>
internal static class FictionBookMetadata
{
    private const string Translator = "trl";

    // Who made the file, which in the words of MARC is the markup editor.
    private const string Maker = "mrk";
    private const string Isbn = "ISBN";

    private static readonly string[] s_people = ["first-name", "middle-name", "last-name", "nickname"];

    internal static BookMetadata Read(XElement root)
    {
        XElement? description = root.First("description"),
            info = description.First("title-info"),
            document = description.First("document-info"),
            published = description.First("publish-info");
        XElement? sequence = info.Named("sequence")
            .Concat(published.Named("sequence"))
            .FirstOrDefault(one => Value(one, "name") is not null);
        return new BookMetadata
        {
            Title = info.First("book-title").Text() ?? published.First("book-name").Text(),
            Subtitle = Custom(description, "subtitle"),
            Contributors =
            [
                .. ReadPeople(info.Named("author"), BookContributor.Author),
                .. ReadPeople(info.Named("translator"), Translator),
                .. ReadPeople(document.Named("author"), Maker),
            ],
            Languages = info.First("lang").Text() is { } language ? [language] : [],
            Identifiers =
            [
                .. document.First("id").Text() is { } id ? [new BookIdentifier(id)] : Array.Empty<BookIdentifier>(),
                .. published.First("isbn").Text() is { } isbn ? [new BookIdentifier(isbn, Isbn)] : Array.Empty<BookIdentifier>(),
            ],
            Subjects =
            [
                .. info.Named("genre")
                    .Select(genre => genre.Text())
                    .Concat(info.First("keywords").Text()?.Split(',', ';').Select(word => word.Trim()) ?? [])
                    .Where(word => word is { Length: > 0 } and not Unknown)
                    .OfType<string>()
                    .Distinct(),
            ],
            Description = ReadAnnotation(info.First("annotation")),
            Publisher = published.First("publisher").Text(),
            Published = published.First("year").Text() ?? ReadDate(info.First("date")),
            Modified = DateTimeOffset.TryParse(
                ReadDate(document.First("date")),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset modified
            )
                ? modified
                : null,
            Rights = Custom(description, "rights"),
            Series = sequence is null ? null : new BookSeries(Value(sequence, "name")!, ReadNumber(Value(sequence, "number"))),
        };
    }

    /// <summary>The description with other metadata. What the file says besides stays, and so does the markup of what is the same.</summary>
    internal static XElement Write(XElement? before, BookMetadata metadata, BookMetadata known, string? coverId)
    {
        XElement? info = before.First("title-info"),
            document = before.First("document-info"),
            published = before.First("publish-info");
        string? year = metadata.Published is [>= '0' and <= '9', >= '0' and <= '9', >= '0' and <= '9', >= '0' and <= '9', ..]
            ? metadata.Published[..4]
            : null;
        bool isSameDate = metadata.Published == known.Published;
        XElement[] cover = coverId is null ? Kept(info, "coverpage") : [new XElement(Book + "coverpage", Picture(coverId))];
        XElement newInfo = new(
            Book + "title-info",
            metadata.Subjects.SequenceEqual(known.Subjects) && info.Named("genre").Any()
                ? Kept(info, "genre")
                : WriteGenres(metadata.Subjects),
            People(info, "author", BookContributor.Author, isNeeded: true),
            One("book-title", metadata.Title ?? ""),
            metadata.Description == known.Description ? Kept(info, "annotation") : WriteAnnotation(metadata.Description),
            metadata.Subjects.SequenceEqual(known.Subjects) ? Kept(info, "keywords") : WriteKeywords(metadata.Subjects),
            isSameDate || year is not null ? Kept(info, "date") : One("date", metadata.Published),
            cover,
            One("lang", metadata.Languages is [var language, ..] ? language : "und"),
            Kept(info, "src-lang"),
            People(info, "translator", Translator, isNeeded: false),
            metadata.Series == known.Series ? Kept(info, "sequence") : WriteSeries(metadata.Series)
        );
        string? isbn = IdentifierOf(metadata, isIsbn: true),
            id = IdentifierOf(metadata, isIsbn: false);
        string? changed = (metadata.Modified ?? DateTimeOffset.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        XElement newDocument = new(
            Book + "document-info",
            People(document, "author", Maker, isNeeded: true),
            Kept(document, "program-used"),
            metadata.Modified == known.Modified && document.First("date") is { } date
                ? Copy(date)
                : new XElement(Book + "date", new XAttribute("value", changed), changed),
            Kept(document, "src-url"),
            Kept(document, "src-ocr"),
            One("id", id ?? document.First("id").Text() ?? Guid.NewGuid().ToString("D")),
            Kept(document, "version") is { Length: > 0 } version ? version : One("version", "1.0"),
            Kept(document, "history"),
            Kept(document, "publisher")
        );
        XElement newPublished = new(
            Book + "publish-info",
            Kept(published, "book-name"),
            One("publisher", metadata.Publisher),
            Kept(published, "city"),
            isSameDate ? Kept(published, "year") : One("year", year),
            One("isbn", isbn),
            // It is read where the book itself names none, and would come back.
            metadata.Series
                is null
            && known.Series is not null
                ? null
                : Kept(published, "sequence")
        );
        return new XElement(
            Book + "description",
            newInfo,
            Kept(before, "src-title-info"),
            newDocument,
            newPublished.HasElements ? newPublished : null,
            before
                .Named("custom-info")
                .Where(one => Value(one, "info-type") is not ("subtitle" or "rights"))
                .Select(Copy)
                .ToArray(),
            WriteCustom("subtitle", metadata.Subtitle),
            WriteCustom("rights", metadata.Rights),
            Kept(before, "output")
        );

        XElement[] People(XElement? parent, string name, string role, bool isNeeded)
        {
            BookContributor[] now = [.. metadata.Contributors.Where(one => one.Role == role)];
            if (now.SequenceEqual(known.Contributors.Where(one => one.Role == role)) && parent.Named(name).Any())
                return Kept(parent, name);
            return now.Length == 0 && isNeeded
                ? [new XElement(Book + name, new XElement(Book + "nickname", "Unknown"))]
                : [.. now.Select(person => WritePerson(name, person))];
        }
    }

    internal static XElement Picture(string id) => new(Book + "image", new XAttribute(LooseXml.XLink + "href", $"#{id}"));

    private static XElement? One(string name, string? text) =>
        text is null ? null : new XElement(Book + name, LooseXml.Clean(text));

    private static XElement[] Kept(XElement? parent, string name) => [.. parent.Named(name).Select(Copy)];

    // Files that name another namespace, or none, become as the schema says.
    private static XElement Copy(XElement element)
    {
        var copy = new XElement(element);
        foreach (XElement one in copy.DescendantsAndSelf())
            one.Name = Book + one.Name.LocalName;
        return copy;
    }

    private static string? Value(XElement element, string name) =>
        (string?)element.Attribute(name) is { } text && Collapse(text) is { Length: > 0 } value ? value : null;

    private static string? Custom(XElement? description, string kind) =>
        description.Named("custom-info").FirstOrDefault(one => Value(one, "info-type") == kind).Text();

    private static XElement? WriteCustom(string kind, string? text) =>
        text is null ? null : new XElement(Book + "custom-info", new XAttribute("info-type", kind), LooseXml.Clean(text));

    private static string? ReadDate(XElement? date) => date is null ? null : Value(date, "value") ?? date.Text();

    private static double? ReadNumber(string? text) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number) ? number : null;

    private static IEnumerable<BookContributor> ReadPeople(IEnumerable<XElement> people, string role)
    {
        foreach (XElement person in people)
        {
            string?[] names = [.. s_people.Select(name => person.First(name).Text())];
            string first = string.Join(' ', names[..2].OfType<string>());
            string name = string.Join(' ', names[..3].OfType<string>());
            if (name.Length > 0)
                yield return new BookContributor(
                    name,
                    role,
                    first.Length > 0 && names[2] is { } last ? $"{last}, {first}" : null
                );
            else if ((names[3] ?? (person.HasElements ? null : person.Text())) is { } nickname)
                yield return new BookContributor(nickname, role);
        }
    }

    private static XElement WritePerson(string name, BookContributor person)
    {
        string[] names;
        if (person.SortName?.Split(',', 2, StringSplitOptions.TrimEntries) is [{ Length: > 0 } last, { Length: > 0 } rest])
        {
            string[] first = Collapse(rest).Split(' ', 2);
            names = [first[0], first.Length > 1 ? first[1] : "", last];
        }
        else
        {
            string[] words = Collapse(person.Name).Split(' ');
            if (words.Length == 1)
                return new XElement(Book + name, One("nickname", words[0]));
            names = [words[0], string.Join(' ', words[1..^1]), words[^1]];
        }

        return new XElement(
            Book + name,
            One("first-name", names[0]),
            names[1].Length == 0 ? null : One("middle-name", names[1]),
            One("last-name", names[2])
        );
    }

    private static string? ReadAnnotation(XElement? annotation)
    {
        if (annotation is null)
            return null;
        IEnumerable<string> lines = annotation
            .Descendants()
            .Where(one => one.Name.LocalName is "p" or "v" or "subtitle" or "text-author")
            .Select(one => Collapse(one.Value))
            .Where(line => line.Length > 0);
        return string.Join('\n', lines) is { Length: > 0 } text ? text : annotation.Text();
    }

    private static XElement? WriteAnnotation(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return null;
        // It may have the markup of HTML.
        XElement? root = description.Contains('<', StringComparison.Ordinal)
            ? LooseXml.Read($"<div>{description}</div>", Html, isHtml: true, out _, CancellationToken.None)
            : null;
        IEnumerable<string> lines = root is null ? description.Split('\n') : FictionBookBuilder.ReadLines(root);
        return new XElement(
            Book + "annotation",
            lines.Select(Collapse).Where(line => line.Length > 0).Select(line => One("p", line)).ToArray()
        );
    }

    private static XElement[] WriteGenres(IEnumerable<string> subjects)
    {
        XElement[] genres = [.. subjects.Where(FictionBookGenres.IsKnown).Select(genre => One("genre", genre)!)];
        return genres.Length > 0 ? genres : [One("genre", Unknown)!];
    }

    private static XElement? WriteKeywords(IEnumerable<string> subjects)
    {
        string words = string.Join(", ", subjects.Where(subject => !FictionBookGenres.IsKnown(subject)));
        return words.Length == 0 ? null : One("keywords", words);
    }

    private static XElement? WriteSeries(BookSeries? series) =>
        series is null
            ? null
            : new XElement(
                Book + "sequence",
                new XAttribute("name", LooseXml.Clean(series.Name)),
                series.Position is { } position ? new XAttribute("number", position.ToString(CultureInfo.InvariantCulture)) : null
            );

    private static string? IdentifierOf(BookMetadata metadata, bool isIsbn) =>
        metadata
            .Identifiers.FirstOrDefault(one =>
                (
                    string.Equals(one.Scheme, Isbn, StringComparison.OrdinalIgnoreCase)
                    || one.Value.StartsWith("urn:isbn:", StringComparison.OrdinalIgnoreCase)
                ) == isIsbn
            )
            ?.Value.Replace("urn:isbn:", "", StringComparison.OrdinalIgnoreCase);

    private const string Unknown = FictionBookGenres.Unknown;
}
