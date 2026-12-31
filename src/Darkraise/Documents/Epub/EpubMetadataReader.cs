using System.Globalization;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Format;

namespace Darkraise.Documents.Epub;

/// <summary>What the package document says about the book, in the words of EPUB 2, EPUB 3 and calibre.</summary>
internal static class EpubMetadataReader
{
    private const string Publication = "publication";

    internal static BookMetadata Read(OpfDocument opf)
    {
        if (opf.Dom?.Element(OpfElements.Metadata) is not { } metadata)
            return new BookMetadata();
        ILookup<string, XElement> refinements = metadata
            .Elements(OpfElements.Meta)
            .Where(meta => ((string?)meta.Attribute("refines"))?.Trim().StartsWith('#') == true)
            .ToLookup(meta => ((string)meta.Attribute("refines")!).Trim()[1..]);
        XElement[] titles = [.. metadata.Elements(OpfElements.Title).Where(title => Text(title) is not null)];
        XElement? main = titles.FirstOrDefault(title => Refine(title, "title-type") is null or "main") ?? titles.FirstOrDefault();
        return new BookMetadata
        {
            Title = main is null ? null : Text(main),
            Subtitle = titles.FirstOrDefault(title => title != main && Refine(title, "title-type") == "subtitle") is { } second
                ? Text(second)
                : null,
            Contributors =
            [
                .. ReadPeople(OpfElements.Creator, BookContributor.Author),
                .. ReadPeople(OpfElements.Contributor, "ctb"),
            ],
            Languages = ReadAll(OpfElements.Language),
            Identifiers = ReadIdentifiers(opf.UniqueIdentifier),
            Subjects = ReadAll(OpfElements.Subject),
            Description = ReadAll(OpfElements.Description).FirstOrDefault(),
            Publisher = ReadAll(OpfElements.Publisher).FirstOrDefault(),
            Published = ReadDate(),
            Modified = ReadModified(),
            Rights = ReadAll(OpfElements.Rights).FirstOrDefault(),
            Series = ReadSeries(),
        };

        string? Refine(XElement element, string property) =>
            (string?)element.Attribute("id") is { } id
                ? refinements[id.Trim()]
                    .Where(meta => (string?)meta.Attribute("property") == property)
                    .Select(Text)
                    .FirstOrDefault()
                : null;

        string[] ReadAll(XName name) => [.. metadata.Elements(name).Select(Text).OfType<string>()];

        IEnumerable<BookContributor> ReadPeople(XName name, string role) =>
            from person in metadata.Elements(name)
            let shown = Text(person)
            where shown is not null
            select new BookContributor(
                shown,
                (string?)person.Attribute(OpfMetadataCreator.Attributes.Role) ?? Refine(person, "role") ?? role,
                (string?)person.Attribute(OpfMetadataCreator.Attributes.FileAs) ?? Refine(person, "file-as")
            );

        BookIdentifier[] ReadIdentifiers(string? unique) =>
            [
                .. metadata
                    .Elements(OpfElements.Identifier)
                    .Where(one => Text(one) is not null)
                    .OrderBy(one => ((string?)one.Attribute("id"))?.Trim() == unique?.Trim() ? 0 : 1)
                    .Select(one => new BookIdentifier(
                        Text(one)!,
                        (string?)one.Attribute(OpfMetadataIdentifier.Attributes.OpfScheme)
                            ?? (string?)one.Attribute(OpfMetadataIdentifier.Attributes.Scheme)
                    )),
            ];

        string? ReadDate()
        {
            XElement[] dates = [.. metadata.Elements(OpfElements.Date)];
            return
                (
                    dates.FirstOrDefault(date => (string?)date.Attribute(OpfMetadataDate.Attributes.Event) == Publication)
                    ?? dates.FirstOrDefault(date => date.Attribute(OpfMetadataDate.Attributes.Event) is null)
                )
                    is { } found
                ? Text(found)
                : null;
        }

        DateTimeOffset? ReadModified()
        {
            string? written =
                FindMeta("dcterms:modified")
                ?? (
                    metadata
                        .Elements(OpfElements.Date)
                        .FirstOrDefault(date => (string?)date.Attribute(OpfMetadataDate.Attributes.Event) == "modification")
                        is { } date
                        ? Text(date)
                        : null
                );
            return DateTimeOffset.TryParse(
                written,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset modified
            )
                ? modified
                : null;
        }

        string? FindMeta(string property) =>
            metadata
                .Elements(OpfElements.Meta)
                .Where(meta => (string?)meta.Attribute("property") == property && meta.Attribute("refines") is null)
                .Select(Text)
                .FirstOrDefault();

        string? FindNamed(string name) =>
            (string?)
                metadata
                    .Elements(OpfElements.Meta)
                    .FirstOrDefault(meta => (string?)meta.Attribute("name") == name)
                    ?.Attribute("content");

        BookSeries? ReadSeries()
        {
            foreach (
                XElement meta in metadata
                    .Elements(OpfElements.Meta)
                    .Where(meta =>
                        (string?)meta.Attribute("property") == "belongs-to-collection" && meta.Attribute("refines") is null
                    )
            )
            {
                if (Text(meta) is { } name && Refine(meta, "collection-type") is (null or "series"))
                    return new BookSeries(name, ReadNumber(Refine(meta, "group-position")));
            }

            return FindNamed("calibre:series") is { Length: > 0 } series
                ? new BookSeries(series, ReadNumber(FindNamed("calibre:series_index")))
                : null;
        }
    }

    private static double? ReadNumber(string? text) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number) ? number : null;

    private static string? Text(XElement element) =>
        string.Join(' ', element.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) is { Length: > 0 } text
            ? text
            : null;
}
