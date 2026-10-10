using System.Collections.Generic;
using System.Linq;
using System.Text;
using Darkraise.Text.Epub.Format;

namespace Darkraise.Text.Epub;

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
    // Set by every code path in this assembly that creates an EpubFile.
    public string AbsolutePath { get; set; } = null!;
    public string Href { get; set; } = null!;
    public EpubContentType ContentType { get; set; }
    public string MimeType { get; set; } = null!;
    public byte[] Content { get; set; } = null!;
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

public class EpubTextFile : EpubFile
{
    public string TextContent
    {
        get => Format.Constants.DefaultEncoding.GetString(Content, 0, Content.Length);
        set => Content = Format.Constants.DefaultEncoding.GetBytes(value);
    }
}
