namespace Darkraise.Web;

/// <summary>How much an issue matters (D4).</summary>
public enum PageIssueSeverity
{
    /// <summary>The page will not look or behave as in a browser: an unsupported value or element, a blocked or missing file, a script not run, a limit reached.</summary>
    NotShown,

    /// <summary>Read and expected to have no visible effect: transitions, <c>will-change</c>, vendor-prefixed duplicates, <c>@media print</c>.</summary>
    Ignored,
}

/// <summary>What an issue is about, as the viewer's badge names it.</summary>
public enum PageIssueKind
{
    /// <summary>A style sheet: a property, value, selector or at-rule outside the supported set.</summary>
    Css,

    /// <summary>The document: an element outside the supported set.</summary>
    Html,

    /// <summary>A web address that gave no file, or one a page without a network names, which is never requested.</summary>
    Network,

    /// <summary>A local file that is missing, refused, too large or unreadable.</summary>
    File,

    /// <summary>A script or event handler that did not run.</summary>
    Script,

    /// <summary>A cap of the parser, the style engine or layout was reached.</summary>
    Limit,

    /// <summary>
    /// A file of this computer or the local network that a page of the internet asked for and did not get
    /// (<see cref="Networking.NetworkFailure.RefusedLocalNetwork"/>). A host can offer the user to allow it for the page's
    /// origin (<see cref="WebPage.Origin"/>) and load the page again.
    /// </summary>
    LocalNetwork,
}

/// <summary>One issue of a page: the first place it was seen and how often.</summary>
/// <param name="Severity">Whether the page shows differently because of it.</param>
/// <param name="Kind">What it is about.</param>
/// <param name="Message">A sentence describing it.</param>
/// <param name="Location">Where it was first seen, as <c>file:line:column</c>, <c>file</c>, or null when unknown.</param>
/// <param name="Count">How many times it was seen.</param>
public sealed record PageReportItem(PageIssueSeverity Severity, PageIssueKind Kind, string Message, string? Location, int Count);

/// <summary>What a page could not show as a browser would, deduplicated by kind and message, in the order first seen.</summary>
public sealed class PageReport
{
    internal PageReport(IReadOnlyList<PageReportItem> items) => Items = items;

    /// <summary>An empty report.</summary>
    public static PageReport Empty { get; } = new([]);

    /// <summary>Gets the items.</summary>
    public IReadOnlyList<PageReportItem> Items { get; }

    /// <summary>Gets the number of <see cref="PageIssueSeverity.NotShown"/> items, which the viewer's strip counts.</summary>
    public int NotShownCount => Items.Count(item => item.Severity == PageIssueSeverity.NotShown);
}
