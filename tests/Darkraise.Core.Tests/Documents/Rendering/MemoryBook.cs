using System.Text;
using Darkraise.Documents;
using Darkraise.Documents.Rendering;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.FontCollections;

namespace Darkraise.Tests.Documents.Rendering;

/// <summary>A book of files in memory. Its sections are those that end in <c>.xhtml</c> , by name, or <c>a.svg</c>.</summary>
internal sealed class MemoryBook(params (string Path, string Text)[] texts) : IBook
{
    private const string Fonts = "tests/assets/verification/conformance/fonts/cases/truetype/";

    private readonly Dictionary<string, byte[]> _files = texts.ToDictionary(
        file => file.Path,
        file => Encoding.UTF8.GetBytes(file.Text)
    );

    /// <summary>Pages of 200 by 140 with margins of 20 in Noto Sans, so that lines of 20 pixels make five to a page.</summary>
    internal static BookPageOptions SmallPages { get; } =
        new()
        {
            Width = 200,
            Height = 140,
            Margin = 20,
            FontFamily = "Noto Sans",
            Css = "body { line-height: 20px } p { margin: 0 }",
            Fonts = new FontCollectionBuilder()
                .AddFile(RepositoryFiles.Path(Fonts + "noto-sans-regular.ttf"))
                .AddFile(RepositoryFiles.Path(Fonts + "noto-serif-regular.ttf"))
                .Build(),
        };

    public BookMetadata Metadata { get; init; } = new() { Title = "A book", Languages = ["en"] };

    public IReadOnlyList<BookSection> Sections =>
        field ??= [
            .. _files
                .Keys.Where(path => path.EndsWith(".xhtml", StringComparison.Ordinal) || path == "a.svg")
                .Order(StringComparer.Ordinal)
                .Select(path => new BookSection(
                    path,
                    path.EndsWith("svg", StringComparison.Ordinal) ? "image/svg+xml" : "application/xhtml+xml"
                )
                {
                    IsFixedLayout = path.Contains("fixed"),
                }),
        ];

    public IReadOnlyList<BookResource> Resources => [];

    public IReadOnlyList<BookNavigationItem> Navigation { get; init; } = [];

    public string? CoverPath => null;

    public bool IsRightToLeft { get; init; }

    internal MemoryBook With(string path, byte[] bytes)
    {
        _files[path] = bytes;
        return this;
    }

    /// <summary>A file that is over the limits.</summary>
    internal string? Refused { get; init; }

    public byte[] ReadResource(string path) =>
        path == Refused ? throw new LimitExceededException("Too much.")
        : _files.TryGetValue(path, out byte[]? bytes) ? bytes
        : throw new MalformedFileException($"No file {path}.");

    public void Dispose() { }

    /// <summary>A document with a body and what its head has.</summary>
    internal static string Page(string body, string head = "") =>
        $"<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title/>{head}</head><body>{body}</body></html>";
}
