using System.Globalization;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

// The icon that a browser's tab shows for the page.
public sealed partial class WebPage
{
    private const int MaxIconBytes = 1 << 20;

    // The size that the icon is wanted for, in pixels: 16 in the layout, on a display at 200 %.
    private const int IconSize = 32;

    /// <summary>
    /// Reads the page's icon: the image that a <c>link</c> element names with <c>rel="icon"</c>, the one nearest to 32 pixels,
    /// or for a page of the web without such an element <c>/favicon.ico</c>. It is asked for as an image of the page is, so what
    /// the page may not reach its icon does not reach either; nothing of this is reported.
    /// </summary>
    /// <returns>
    /// A task that completes on the owner thread's post queue with the bytes as they came, which are not trusted; null when there
    /// is no icon, one of more than 1 MiB, or another page by then.
    /// </returns>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public Task<ReadOnlyMemory<byte>?> ReadIconAsync()
    {
        CheckAccess();
        if (_current is not { } page || IconOf(page) is not { IsLoadable: true } icon)
            return Task.FromResult<ReadOnlyMemory<byte>?>(null);
        if (page.Identity.Guard is { } guard && guard.GateOf(PolicyDirective.Image).RefusalOf(icon) is { } refusal)
        {
            guard.TellRefusal(guard.GateOf(PolicyDirective.Image), icon);
            (PageIssueKind kind, string message) = ReportClassification.Unloaded("icon", icon.Location, icon, refusal);
            guard.Tell(kind, message);
            return Task.FromResult<ReadOnlyMemory<byte>?>(null);
        }
        var done = new TaskCompletionSource<ReadOnlyMemory<byte>?>();
        page.Files.Read(
            icon,
            NetworkDestination.Image,
            static file =>
                file is { Reason: null, Content.Length: > 0 and <= MaxIconBytes } ? file.Content : (ReadOnlyMemory<byte>?)null,
            bytes => done.TrySetResult(ReferenceEquals(page, _current) ? bytes : null),
            most: MaxIconBytes
        );
        return done.Task;
    }

    private static WebReference? IconOf(Load page)
    {
        (HtmlElement Link, int Distance)? best = null;
        foreach (HtmlElement link in page.Document.Descendants().OfType<HtmlElement>())
        {
            if (
                link is not { LocalName: "link", IsSvg: false }
                || !TokensOf(link, "rel").Contains("icon", StringComparer.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(link.GetAttributeValue("href"))
                || IsVectorIcon(link)
            )
                continue;
            int distance = TokensOf(link, "sizes").Select(DistanceOf).DefaultIfEmpty(IconSize).Min();
            // Of equal ones the last, as browsers take it.
            if (best is not { } known || distance <= known.Distance)
                best = (link, distance);
        }
        if (best is { } found)
            return page.Identity.Resolve(found.Link.GetAttributeValue("href")!.Trim());
        return page.Identity.IsWeb && WebOrigin.Of(page.Identity.Address) is { IsOpaque: false } origin
            ? page.Identity.Resolve($"{origin}/favicon.ico")
            : null;
    }

    private static string[] TokensOf(HtmlElement element, string attribute) =>
        element.GetAttributeValue(attribute)?.Split(Spaces.ToCharArray(), StringSplitOptions.RemoveEmptyEntries) ?? [];

    // Who shows an icon decodes pictures made of pixels alone.
    private static bool IsVectorIcon(HtmlElement link) =>
        link.GetAttributeValue("type")?.Contains("svg", StringComparison.OrdinalIgnoreCase) == true
        || link.GetAttributeValue("href")!.Split('?', '#')[0].EndsWith(".svg", StringComparison.OrdinalIgnoreCase);

    // Smaller ones look worse than larger ones.
    private static int DistanceOf(string size) =>
        int.TryParse(size.Split('x', 'X')[0], NumberStyles.None, CultureInfo.InvariantCulture, out int width)
            ? width >= IconSize
                ? width - IconSize
                : 4 * (IconSize - width)
            : IconSize;
}
