using System.IO.Compression;
using System.Text;
using Darkraise.Documents.Office;
using Darkraise.Documents.Office.Presentation;
using Darkraise.Documents.Office.Spreadsheet;
using Darkraise.Documents.Office.Word;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>office-read</c> target: an Office file, or its parts in plain text, which this packs: <c>path</c>, a line end and the
/// content, with a zero byte between two parts. What is read can be saved, and the copy says the same; its HTML has nothing
/// that runs; and the file with new properties has these and the same content.
/// </summary>
public static class OfficeReadTarget
{
    /// <summary>A larger file returns before the reader.</summary>
    public const int MaxFileBytes = 65_536;

    private const string Types = "[Content_Types].xml";
    private const string Relations = "_rels/.rels";

    private const int MaxParts = 200;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "office-read",
            ["Darkraise.Documents.Office"],
            [
                "src/Darkraise/Documents/Office",
                "tests/Darkraise.Imaging.Testing/Fuzzing/OfficeReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/HarmlessHtml.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1 << 23, IdentifyBudget: 1 << 26, BufferBudget: 1 << 28, HeapCeiling: 1 << 28),
            "office-read.dict",
            false,
            Run,
            error => error is FileFormatException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        byte[] file = input.Span.StartsWith("PK"u8) ? input.ToArray() : Pack(input.Span);
        OfficeKind kind = OfficeFile.GetKind(ByteSource.FromMemory(file));
        context.MarkIdentifyDone();
        var options = new OfficeOptions
        {
            MaxParts = MaxParts,
            MaxItems = 50_000,
            MaxPartBytes = 1 << 20,
        };
        string text = Read(kind, file, options, true, context.CancellationToken);

        var added = new OfficeProperties
        {
            Title = "New",
            Custom = new Dictionary<string, object> { ["one"] = 1L },
        };
        using var changed = new MemoryStream();
        OfficeFile.WriteProperties(ByteSource.FromMemory(file), changed, added, options);
        byte[] renamed = changed.ToArray();
        OfficeProperties properties = OfficeFile.ReadProperties(ByteSource.FromMemory(renamed));
        if (properties.Title != "New" || properties.Custom.GetValueOrDefault("one") is not 1L)
            throw new InvalidOperationException("The new properties are not there.");
        if (Read(kind, renamed, OfficeOptions.Default, false, context.CancellationToken) != text)
            throw new InvalidOperationException("New properties changed the content.");
    }

    private static string Read(OfficeKind kind, byte[] file, OfficeOptions options, bool isSaved, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        IByteSource source = ByteSource.FromMemory(file);
        switch (kind)
        {
            case OfficeKind.Document:
                using (WordDocument document = WordDocument.Open(source, options, token))
                {
                    HarmlessHtml.Check(document.ToHtml());
                    _ = document.GetText();
                    // Not GetText, which has the signs of lists: a copy counts with plain numbers.
                    var text = new StringBuilder();
                    Append(text, document.Blocks);
                    // Rows and cells without anything get an empty paragraph in a new document.
                    string words = string.Join('\n', text.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
                    return Compare(kind, words, isSaved, document.Save, token);
                }

            case OfficeKind.Workbook:
                using (Workbook workbook = Workbook.Open(source, options, token))
                {
                    var text = new StringBuilder();
                    foreach (Worksheet sheet in workbook.Sheets)
                    {
                        // A cell with nothing but a formula that leads out of the file is left out of a copy, and so may its row be.
                        IEnumerable<string> rows = sheet
                            .GetText()
                            .Split('\n')
                            .Select(line => line.TrimEnd('\t'))
                            .Where(line => line.Length > 0);
                        text.Append(sheet.Name).Append('\n').Append(string.Join('\n', rows)).Append('\n');
                        text.Append(sheet.Notes.Count).Append('\n');
                    }

                    return Compare(kind, text.ToString(), isSaved, workbook.Save, token);
                }

            case OfficeKind.Presentation:
                using (SlideShow show = SlideShow.Open(source, options, token))
                {
                    HarmlessHtml.Check(show.ToHtml());
                    // The rows of a new table are all as long as the longest.
                    string lines = string.Join('\n', show.GetText().Split('\n').Select(line => line.TrimEnd('\t')));
                    return Compare(kind, lines, isSaved, show.Save, token);
                }

            default:
                return "";
        }
    }

    private static void Append(StringBuilder text, IList<WordBlock> blocks)
    {
        foreach (WordBlock block in blocks)
        {
            if (block is WordParagraph paragraph)
                text.Append(paragraph.Text).Append('\n');
            else
            {
                foreach (WordCell cell in ((WordTable)block).Rows.SelectMany(row => row.Cells))
                    Append(text, cell.Blocks);
            }
        }
    }

    private static string Compare(
        OfficeKind kind,
        string text,
        bool isSaved,
        Action<Stream, CancellationToken> save,
        CancellationToken token
    )
    {
        if (!isSaved)
            return text;
        using var copy = new MemoryStream();
        try
        {
            save(copy, token);
        }
        // Another program wrote what this one would not.
        catch (InvalidOperationException)
        {
            return text;
        }

        string again;
        try
        {
            again = Read(kind, copy.ToArray(), OfficeOptions.Default, false, token);
        }
        catch (FileFormatException error)
        {
            throw new InvalidOperationException("The saved copy cannot be read.", error);
        }

        if (again.TrimEnd('\n') != text.TrimEnd('\n'))
            throw new InvalidOperationException("The saved copy says something else.");
        return text;
    }

    private static byte[] Pack(ReadOnlySpan<byte> parts)
    {
        using var file = new MemoryStream();
        using (var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            var names = new HashSet<string>();
            string main = "";
            foreach (Range range in parts.Split((byte)0))
            {
                ReadOnlySpan<byte> part = parts[range];
                int end = part.IndexOf((byte)'\n');
                if (end < 0 || names.Count == MaxParts)
                    continue;
                string name = Encoding.UTF8.GetString(part[..end]);
                if (names.Count == 0)
                    main = name;
                // Bytes that are no UTF-8 become longer, and a ZIP file has two bytes for the length of a name.
                if (name.Length > 0 && Encoding.UTF8.GetByteCount(name) <= ushort.MaxValue && names.Add(name))
                    Write(archive, name, part[(end + 1)..]);
            }

            string type = main.Split('/')[0] switch
            {
                "word" => "wordprocessingml.document",
                "xl" => "spreadsheetml.sheet",
                _ => "presentationml.presentation",
            };
            if (!names.Contains(Types))
                Write(
                    archive,
                    Types,
                    Encoding.UTF8.GetBytes(
                        "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                            + "<Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/>"
                            + $"<Override PartName=\"/{main}\" ContentType=\"application/vnd.openxmlformats-officedocument.{type}.main+xml\"/></Types>"
                    )
                );
            if (!names.Contains(Relations))
                Write(
                    archive,
                    Relations,
                    Encoding.UTF8.GetBytes(
                        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"r1\" "
                            + "Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" "
                            + $"Target=\"{main}\"/></Relationships>"
                    )
                );
        }

        return file.ToArray();
    }

    private static void Write(ZipArchive archive, string name, ReadOnlySpan<byte> content)
    {
        using Stream part = archive.CreateEntry(name, CompressionLevel.NoCompression).Open();
        part.Write(content);
    }
}
