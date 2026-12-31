namespace Darkraise.Text.Html.Sanitizing;

/// <summary>
/// What <see cref="HtmlSanitizer"/> keeps. Names are compared without case. Some things are never kept, whatever is named
/// here: <c>script</c>, <c>style</c>, <c>iframe</c>, <c>object</c>, <c>svg</c>, <c>math</c>, <c>form</c>, <c>button</c>,
/// <c>select</c>, <c>textarea</c> and the like; the attributes that begin with <c>on</c>, <c>srcdoc</c>, <c>srcset</c>,
/// <c>imagesrcset</c> and <c>http-equiv</c>; and the schemes <c>javascript</c>, <c>vbscript</c> and <c>data</c>, the last but
/// for pictures (<see cref="AllowDataImages"/>).
/// </summary>
public sealed class HtmlSanitizerOptions
{
    /// <summary>The elements kept by default: text, headings, lists, tables, links and pictures.</summary>
    public static IReadOnlyList<string> DefaultTags { get; } =
    [
        .. (
            "a abbr address article aside b bdi bdo blockquote br caption center cite code col colgroup dd del details dfn "
            + "div dl dt em figcaption figure footer h1 h2 h3 h4 h5 h6 header hr i img input ins kbd li main mark nav ol p "
            + "picture pre q rp rt ruby s samp section small span strike strong sub summary sup table tbody td tfoot th "
            + "thead time tr tt u ul var wbr"
        ).Split(' '),
    ];

    /// <summary>The attributes kept by default, on any element.</summary>
    public static IReadOnlyList<string> DefaultAttributes { get; } =
    [
        .. (
            "abbr align alt axis border cellpadding cellspacing cite colspan datetime dir height href hreflang id lang name "
            + "nowrap open reversed rowspan scope span src start summary title type valign value width"
        ).Split(' '),
    ];

    /// <summary>The settings a call without any uses.</summary>
    // The lists above have to be there before it.
    public static HtmlSanitizerOptions Default { get; } = new();

    /// <summary>
    /// The schemes an address may begin with; one without a scheme is always kept. By default <c>http</c>, <c>https</c>,
    /// <c>ftp</c>, <c>mailto</c>, <c>tel</c>, <c>xmpp</c>, <c>irc</c> and <c>ircs</c>.
    /// </summary>
    public IReadOnlyCollection<string> AllowedSchemes { get; init; } =
    ["http", "https", "ftp", "mailto", "tel", "xmpp", "irc", "ircs"];

    /// <summary>
    /// The elements that are kept. Of others the text and the elements in them stay, but for those whose content is no
    /// text to read. An <c>input</c> is kept as a checkbox that cannot be changed, and not as anything else.
    /// </summary>
    public IReadOnlyCollection<string> AllowedTags { get; init; } = DefaultTags;

    /// <summary>
    /// The attributes that are kept. Without <c>class</c>, a class whose name begins with <c>language-</c> still stays on
    /// code. An address in any of them is checked. For <c>style</c> see <see cref="AllowedStyles"/>.
    /// </summary>
    public IReadOnlyCollection<string> AllowedAttributes { get; init; } = DefaultAttributes;

    /// <summary>
    /// The CSS properties that a <c>style</c> attribute may set, with plain words, numbers and colours for values. None by
    /// default, so that no <c>style</c> is kept.
    /// </summary>
    public IReadOnlyCollection<string> AllowedStyles { get; init; } = [];

    /// <summary>Whether a picture may be in its address (<c>data:</c>), as PNG, JPEG, GIF or WebP. On by default.</summary>
    public bool AllowDataImages { get; init; } = true;

    /// <summary>
    /// What is put before the names of <c>id</c> and <c>name</c>, and of the links to them, so that they do not take the
    /// place of names that the page around them uses.
    /// </summary>
    public string IdPrefix { get; init; } = "user-content-";
}
