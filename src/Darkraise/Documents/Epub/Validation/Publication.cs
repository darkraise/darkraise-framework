using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>A file that the manifest names.</summary>
internal sealed class ManifestItem(XElement element, string id, BookUrl url, string mediaType)
{
    internal XElement Element => element;

    internal string Id => id;

    internal BookUrl Url => url;

    internal string Path => url.Path;

    internal bool IsRemote => url.Kind == UrlKind.Remote;

    internal string MediaType => mediaType;

    internal string? Fallback { get; init; }

    internal string? FallbackStyle { get; init; }

    internal string? Overlay { get; init; }

    internal HashSet<string> Properties { get; init; } = [];

    /// <summary>The place in the spine, from 0; negative when it is not in it.</summary>
    internal int SpinePlace { get; set; } = -1;

    internal bool IsLinear { get; set; } = true;

    internal bool IsFixedLayout { get; set; }

    /// <summary>What the document turned out to have: <c>scripted</c>, <c>svg</c>, <c>mathml</c>, <c>switch</c>, <c>remote-resources</c>.</summary>
    internal HashSet<string> Features { get; } = [];

    /// <summary>The identifiers of its elements in their order, with the names of the elements; null when it was not read.</summary>
    internal Dictionary<string, (int Order, string Element)>? Ids { get; set; }

    /// <summary>The classes that its style sheets have rules for.</summary>
    internal HashSet<string> StyledClasses { get; } = [];

    internal bool HasStyles { get; set; }
}

/// <summary>What the parts of a book refer to in each other.</summary>
internal enum LinkKind
{
    Hyperlink,

    /// <summary>A link of the table of contents or of another list of the navigation document.</summary>
    Navigation,
    NcxTarget,
    Image,

    /// <summary>A picture of a <c>picture</c> element.</summary>
    PictureImage,
    PictureSource,
    Audio,
    Video,
    Poster,
    Font,
    StyleSheet,
    Script,
    Object,
    Embed,
    Frame,
    InputImage,
    Track,
    Citation,
    SvgPaint,
    SvgClip,
    SvgUse,
    OverlayText,
    OverlayAudio,

    /// <summary>A resource that is named for another reason, and only has to be there.</summary>
    Other,
}

internal sealed record Link(LinkKind Kind, string Source, XObject? At, BookUrl Url)
{
    /// <summary>Whether the source gives another way to show the same.</summary>
    internal bool HasFallback { get; init; }

    /// <summary>The media type that the source says it has.</summary>
    internal string DeclaredType { get; init; } = "";

    internal (int Line, int Column) Place { get; init; }
}

/// <summary>The book that is checked, as its package document has it, and all links that were found.</summary>
internal sealed class Publication
{
    // A chain may be a circle.
    private const int MaxFallbacks = 32;

    /// <summary>The files of the archive by their paths; null when one file is checked on its own.</summary>
    internal Dictionary<string, Func<byte[]>>? Files { get; init; }

    internal string PackagePath { get; set; } = "";

    internal List<ManifestItem> Items { get; } = [];

    internal Dictionary<string, ManifestItem> ById { get; } = new(StringComparer.Ordinal);

    internal Dictionary<string, ManifestItem> ByPath { get; } = new(StringComparer.Ordinal);

    internal List<ManifestItem> Spine { get; } = [];

    internal List<Link> Links { get; } = [];

    internal string? UniqueIdentifier { get; set; }

    internal string? ActiveClass { get; set; }

    internal string? PlaybackActiveClass { get; set; }

    /// <summary>The style sheets a document uses: the document, then the sheet.</summary>
    internal List<(string Document, string Sheet)> Sheets { get; } = [];

    internal HashSet<string> SheetsRead { get; } = [];

    internal ManifestItem? Find(string path) => ByPath.GetValueOrDefault(path);

    /// <summary>The first item of a chain of fallbacks that fits; null when none does.</summary>
    internal ManifestItem? FallbackOf(ManifestItem item, Func<ManifestItem, bool> fits)
    {
        ManifestItem? one = item;
        for (int i = 0; i < MaxFallbacks && one is not null; i++, one = ById.GetValueOrDefault(one.Fallback ?? ""))
        {
            if (fits(one))
                return one;
        }

        return null;
    }
}
