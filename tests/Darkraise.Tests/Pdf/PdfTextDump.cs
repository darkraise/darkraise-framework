using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Pdf;
using Darkraise.Pdf.Text;

namespace Darkraise.Tests.Pdf;

/// <summary>What a PDF file says, in the form tools/conformance/pdf_generate.py compares with PDFium.</summary>
internal sealed record PdfTextDump
{
    /// <summary>The bookmarks: how deep each lies, its title, and the page it leads to or -1.</summary>
    [JsonPropertyName("outline")]
    public OutlineEntry[] Outline { get; init; } = [];

    /// <summary>The attachments' names, each with a hash of its bytes.</summary>
    [JsonPropertyName("attachments")]
    public Dictionary<string, string> Attachments { get; init; } = [];

    /// <summary>The pages that show text, by their numbers from 0.</summary>
    [JsonPropertyName("pages")]
    public Dictionary<int, PageEntry> Pages { get; init; } = [];

    internal static PdfTextDump Read(PdfDocument document, CancellationToken cancellationToken)
    {
        var pages = new Dictionary<int, PageEntry>();
        foreach (PdfPage page in document.Pages)
        {
            IReadOnlyList<PdfCharacter> characters = page.GetText(cancellationToken).Characters;
            if (characters.Count > 0)
                pages.Add(page.Index, PageEntry.Create(characters));
        }

        return new PdfTextDump
        {
            Outline = [.. GetEntries(document.GetOutline(cancellationToken), 0)],
            Attachments = document
                .GetAttachments(cancellationToken)
                .ToDictionary(
                    attachment => attachment.Name,
                    attachment => Convert.ToHexStringLower(SHA256.HashData(attachment.Read(cancellationToken).Span))[..16]
                ),
            Pages = pages,
        };
    }

    private static IEnumerable<OutlineEntry> GetEntries(IReadOnlyList<PdfOutlineItem> items, int depth) =>
        items.SelectMany(item =>
            GetEntries(item.Items, depth + 1).Prepend(new OutlineEntry(depth, item.Title, item.Destination?.PageIndex ?? -1))
        );

    internal sealed record OutlineEntry(
        [property: JsonPropertyName("depth")] int Depth,
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("page")] int Page
    );

    /// <param name="Text">The characters.</param>
    /// <param name="Kinds">A digit for each: its <see cref="PdfCharacterOrigin"/>.</param>
    /// <param name="Places">Where each begins, in tenths of a point: X, Y, X, Y and so on.</param>
    /// <param name="Boxes">Four numbers and the size for each, which only the comparison with PDFium uses.</param>
    internal sealed record PageEntry(
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("kinds")] string Kinds,
        [property: JsonPropertyName("places")] double[] Places,
        [property: JsonPropertyName("boxes"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Boxes
    )
    {
        internal static PageEntry Create(IReadOnlyList<PdfCharacter> characters) =>
            new(
                string.Concat(characters.Select(character => character.Value.ToString())),
                string.Concat(characters.Select(character => (int)character.Origin)),
                [.. characters.SelectMany(character => (double[])[character.X * 10, character.Y * 10])],
                [
                    .. characters.SelectMany(character =>
                        (double[])
                            [
                                character.Bounds.Left,
                                character.Bounds.Bottom,
                                character.Bounds.Right,
                                character.Bounds.Top,
                                character.FontSize,
                            ]
                    ),
                ]
            );
    }

    internal static readonly JsonSerializerOptions Json = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };
}
