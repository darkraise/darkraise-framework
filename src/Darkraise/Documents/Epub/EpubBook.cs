using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Documents.Epub.Format;

namespace Darkraise.Documents.Epub;

public class EpubBook
{
    internal const string AuthorsSeparator = ", ";

    /// <summary>
    /// Read-only raw epub format structures.
    /// </summary>
    // Always set by EpubPackage.Materialize.
    public EpubFormat Format { get; internal set; } = null!;

    public string? Title => Opf.Metadata.Titles.FirstOrDefault();

    public IEnumerable<string> Authors => Opf.Metadata.Creators.Select(creator => creator.Text);

    /// <summary>
    /// All files within the EPUB.
    /// </summary>
    // Always set by EpubPackage.Materialize.
    public EpubResources Resources { get; internal set; } = null!;

    /// <summary>
    /// EPUB format specific resources.
    /// </summary>
    // Always set by EpubPackage.Materialize.
    public EpubSpecialResources SpecialResources { get; internal set; } = null!;

    public byte[]? CoverImage { get; internal set; }

    public IList<EpubChapter> TableOfContents { get; internal set; } = [];

    // Always set by OpfReader.Read when the book is materialized.
    private OpfDocument Opf => Format.Opf!;

    /// <summary>
    /// The text of the documents that are read in turn: each paragraph, heading, list item and table row on a line of its own, and
    /// white space as a page shows it.
    /// </summary>
    public string ToPlainText()
    {
        var builder = new StringBuilder();
        foreach (var html in SpecialResources.HtmlInReadingOrder)
        {
            builder.Append(Html.GetContentAsPlainText(html.TextContent));
            builder.Append('\n');
        }
        return builder.ToString().Trim();
    }
}

public class EpubChapter
{
    public string? Id { get; set; }
    public string? AbsolutePath { get; set; }
    public string? RelativePath { get; set; }
    public string? HashLocation { get; set; }
    public string? Title { get; set; }

    public EpubChapter? Parent { get; set; }
    public EpubChapter? Previous { get; set; }
    public EpubChapter? Next { get; set; }
    public IList<EpubChapter> SubChapters { get; set; } = new List<EpubChapter>();

    public override string ToString()
    {
        return $"Title: {Title}, Subchapter count: {SubChapters.Count}";
    }
}

public class EpubResources
{
    public IList<EpubTextFile> Html { get; internal set; } = new List<EpubTextFile>();
    public IList<EpubTextFile> Css { get; internal set; } = new List<EpubTextFile>();
    public IList<EpubByteFile> Images { get; internal set; } = new List<EpubByteFile>();
    public IList<EpubByteFile> Fonts { get; internal set; } = new List<EpubByteFile>();
    public IList<EpubFile> Other { get; internal set; } = new List<EpubFile>();

    /// <summary>
    /// This is a concatination of all the resources files in the epub: html, css, images, etc.
    /// </summary>
    public IList<EpubFile> All { get; internal set; } = new List<EpubFile>();
}

public class EpubSpecialResources
{
    // Always set by EpubPackage.Materialize.
    public EpubTextFile Ocf { get; internal set; } = null!;
    public EpubTextFile Opf { get; internal set; } = null!;
    public IList<EpubTextFile> HtmlInReadingOrder { get; internal set; } = new List<EpubTextFile>();
}

public abstract class EpubFile
{
    public required string AbsolutePath { get; set; }
    public required string Href { get; set; }
    public EpubContentType ContentType { get; set; }
    public required string MimeType { get; set; }
    public required byte[] Content { get; set; }
}

public class EpubByteFile : EpubFile
{
    internal EpubTextFile ToTextFile()
    {
        return new EpubTextFile
        {
            Content = Content,
            ContentType = ContentType,
            AbsolutePath = AbsolutePath,
            Href = Href,
            MimeType = MimeType,
        };
    }
}

public partial class EpubTextFile : EpubFile
{
    /// <summary>
    /// The text of the file, in the encoding it has. A new text is kept as UTF-8, and its XML declaration is made to say so.
    /// </summary>
    public string TextContent
    {
        get => XmlText.Decode(Content);
        set => Content = Format.Constants.DefaultEncoding.GetBytes(DeclaredAsUtf8(value));
    }

    private static string DeclaredAsUtf8(string text)
    {
        Group name = DeclaredEncoding().Match(text).Groups["name"];
        return name.Success && !name.ValueSpan.Equals("utf-8", StringComparison.OrdinalIgnoreCase)
            ? string.Concat(text.AsSpan(0, name.Index), "utf-8", text.AsSpan(name.Index + name.Length))
            : text;
    }

    [GeneratedRegex("""\A\s*<\?xml[^>]*?\sencoding\s*=\s*["'](?<name>[^"'>]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex DeclaredEncoding();
}
