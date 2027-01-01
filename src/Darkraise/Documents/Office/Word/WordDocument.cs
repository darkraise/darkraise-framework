using System.Text;
using Darkraise.Documents.Office.Packaging;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Documents.Office.Word;

/// <summary>A Word document (DOCX, DOCM, DOTX, DOTM), read or made anew.</summary>
/// <remarks>
/// Reading gives text, structure and pictures, not the look of pages. Saving writes a new file from what is here: of a document
/// that was read, it does not keep what this model has no place for, such as charts, forms and macros. An object is not safe
/// for use by several threads at once.
/// </remarks>
/// <example>
/// <code>
/// using WordDocument document = WordDocument.Open("report.docx");
/// foreach (WordParagraph heading in document.Blocks.OfType&lt;WordParagraph&gt;().Where(one => one.HeadingLevel > 0))
///     Console.WriteLine(heading.Text);
/// </code>
/// </example>
public sealed class WordDocument : IDisposable
{
    private readonly OfficePackage? _package;

    /// <summary>Makes an empty document.</summary>
    public WordDocument() { }

    private WordDocument(OfficePackage package)
    {
        _package = package;
        string root = package.Root ?? throw new MalformedFileException("The file does not say where its document is.");
        using PartReader xml = package.OpenXml(root)!;
        if (xml.Space is not OfficeNamespace.Word)
            throw new UnsupportedFormatException("The file is an Office file, but no Word document.");
        Properties = OfficePropertiesReader.Read(package);

        List<Relationship> parts = package.Relationships(root);
        var context = new WordContext(
            WordStyles.Read(package, PathOf("styles")),
            WordNumbering.Read(package, PathOf("numbering")),
            HasEvenPages(package, PathOf("settings"))
        );
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name == "body")
                new WordReader(package, context, root).ReadBlocks(xml, Blocks);
        }

        context.ReadNotes(package, PathOf("footnotes"), WordNoteKind.Footnote);
        context.ReadNotes(package, PathOf("endnotes"), WordNoteKind.Endnote);
        foreach ((bool isHeader, string path, WordPages pages) in context.PageTexts)
        {
            using PartReader? part = package.OpenXml(path);
            if (part is null)
                continue;
            var text = new WordPageText(pages);
            new WordReader(package, context, path).ReadBlocks(part, text.Blocks);
            (isHeader ? Headers : Footers).Add(text);
        }

        context.ReadNotes(package, PathOf("comments"), WordNoteKind.Comment);
        Notes = context.Notes;
        Page = context.Page;

        string? PathOf(string type) => parts.Find(one => one.Type == type && !one.IsExternal)?.Target;
    }

    private static bool HasEvenPages(OfficePackage package, string? path)
    {
        using PartReader? xml = package.OpenXml(path);
        if (xml is null)
            return false;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name == "evenAndOddHeaders")
                return xml.GetSwitch("val", true);
        }

        return false;
    }

    /// <summary>What the document says about itself.</summary>
    public OfficeProperties Properties { get; set; } = new();

    /// <summary>The paragraphs and tables of the body.</summary>
    public IList<WordBlock> Blocks { get; } = [];

    /// <summary>The texts at the head of the pages, without those that are switched off. A saved document has the last of each kind.</summary>
    public IList<WordPageText> Headers { get; } = [];

    /// <summary>The texts at the foot of the pages, without those that are switched off. A saved document has the last of each kind.</summary>
    public IList<WordPageText> Footers { get; } = [];

    /// <summary>The notes and comments of a document that was read, in the order of their marks.</summary>
    public IReadOnlyList<WordNote> Notes { get; } = [];

    /// <summary>The size of the pages; that of the last ones when there are several.</summary>
    public WordPage Page { get; set; } = new();

    /// <summary>Opens a document. Its pictures are read when they are asked for, so the file stays open.</summary>
    /// <param name="path">The file.</param>
    /// <param name="options">The limits; null for <see cref="OfficeOptions.Default"/>.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <returns>The document. Dispose it.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="FileFormatException">It is no Word document of Office 2007 or later, or it is damaged or protected.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static WordDocument Open(string path, OfficeOptions? options = null, CancellationToken cancellationToken = default) =>
        Open(ByteSource.FromFile(path), options, cancellationToken);

    /// <summary>Opens a document from bytes.</summary>
    /// <param name="source">The file. The document disposes it, also when this method throws.</param>
    /// <param name="options">The limits; null for <see cref="OfficeOptions.Default"/>.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <returns>The document. Dispose it.</returns>
    /// <exception cref="FileFormatException">It is no Word document of Office 2007 or later, or it is damaged or protected.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static WordDocument Open(
        IByteSource source,
        OfficeOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        return OfficePackage.Open(
            source,
            options ?? OfficeOptions.Default,
            package => new WordDocument(package),
            cancellationToken
        );
    }

    /// <summary>
    /// The text that is shown in the body: a line for each paragraph with its label, and for each row of a table with tabs
    /// between the cells.
    /// </summary>
    /// <returns>The text; its lines end with <c>\n</c>.</returns>
    public string GetText()
    {
        var text = new StringBuilder();
        Write(Blocks, "\n");
        return text.ToString();

        void Write(IList<WordBlock> blocks, string end)
        {
            foreach (WordBlock block in blocks)
            {
                if (block is WordParagraph paragraph)
                {
                    if (paragraph.ListItem is { Label.Length: > 0 } item)
                        text.Append(item.Label).Append('\t');
                    text.Append(paragraph.Text).Append(end);
                }
                else
                {
                    foreach (WordRow row in ((WordTable)block).Rows)
                    {
                        for (int i = 0; i < row.Cells.Count; i++)
                        {
                            if (i > 0)
                                text.Append('\t');
                            int start = text.Length;
                            Write(row.Cells[i].Blocks, "\n");
                            while (text.Length > start && text[^1] == '\n')
                                text.Length--;
                        }

                        text.Append('\n');
                    }
                }
            }
        }
    }

    /// <summary>
    /// Writes the body with its foot- and endnotes as HTML that belongs into the body of a page: headings, lists, tables, links
    /// and pictures, but no colours and fonts. Nothing in it runs.
    /// </summary>
    /// <param name="addressOf">
    /// Gives the address of a picture, or null to leave it out. Without it, pictures that browsers know are in the text itself,
    /// until they come to 128 MiB.
    /// </param>
    /// <returns>The HTML.</returns>
    /// <exception cref="ObjectDisposedException">The document was disposed, and it has pictures.</exception>
    public string ToHtml(Func<WordPicture, string?>? addressOf = null) => new WordHtmlWriter(addressOf).Write(this);

    /// <summary>Writes the document as a new DOCX file. The same document gives the same bytes.</summary>
    /// <param name="path">
    /// The file. It is replaced when all is written, so it may be the one that the pictures are read from, and stays as it was when
    /// this method throws. Other names of it (hard links) keep the old file.
    /// </param>
    /// <param name="cancellationToken">Ends the writing.</param>
    /// <inheritdoc cref="Save(Stream, CancellationToken)" path="/exception"/>
    public void Save(string path, CancellationToken cancellationToken = default) =>
        FileReplacement.Write(path, stream => Save(stream, cancellationToken));

    /// <summary>Writes the document as a new DOCX file. The same document gives the same bytes.</summary>
    /// <param name="stream">Where to. It stays open.</param>
    /// <param name="cancellationToken">Ends the writing; the stream then has a part of a file.</param>
    /// <exception cref="ObjectDisposedException">The document was disposed, and it has pictures.</exception>
    /// <exception cref="ArgumentException">A custom property is of a type that a file cannot have.</exception>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public void Save(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        WordWriter.Write(this, stream, cancellationToken);
    }

    /// <inheritdoc/>
    public void Dispose() => _package?.Dispose();
}
