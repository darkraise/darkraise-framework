using System.Text;
using Darkraise.Css;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>
/// The SVG files that <c>use</c> elements name (SVG 2 §5.6), each read once when a drawing first needs it. Only a web page has
/// them, and only of its own origin, wherever a redirect leads: what is copied from a file can be measured by the page.
/// </summary>
internal sealed class SvgFiles(PageFiles files, PageIdentity page, StyleEngine styles, Func<bool> isAlive, Action read)
{
    private const int MaxFiles = 64;

    // Of all files together. Their elements take many times as much.
    private const int MaxBytes = 4 * 1024 * 1024;

    private const int MaxDepth = 256;

    /// <summary>A file with its own style sheets, and its elements by id.</summary>
    internal sealed record Drawing(HtmlDocument Document, StyleEngine Styles, SvgTargets Targets);

    // Without a drawing and an issue while the file is read.
    private sealed class Entry
    {
        public Drawing? Drawing { get; set; }

        public string? Issue { get; set; }
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private long _bytes;

    /// <summary>Lets go of what the drawings of the last paint were computed with.</summary>
    public void Forget()
    {
        foreach (Entry entry in _entries.Values)
            entry.Drawing?.Styles.ForgetCopies();
    }

    /// <summary>Finds the file of a reference, and asks for it where that was not done yet.</summary>
    /// <param name="reference">The reference of a use element.</param>
    /// <param name="use">The element.</param>
    /// <param name="issue">Why the file is not shown; null while it is read.</param>
    /// <returns>The file, or null.</returns>
    public Drawing? Find(string reference, HtmlElement use, out string? issue)
    {
        WebReference file = page.Resolve(reference);
        if (file.Kind != WebReferenceKind.Web || !page.IsOwn(file.Location))
        {
            issue = "An SVG use element that names a file of another origin is not shown.";
            return null;
        }
        if (!_entries.TryGetValue(file.Location, out Entry? entry))
        {
            if (_entries.Count >= MaxFiles)
            {
                issue = "The SVG use elements of the page name too many files: the rest are not shown.";
                return null;
            }
            _entries[file.Location] = entry = new Entry();
            Ask(file, entry, ReferrerPolicies.OfElement(use));
        }
        issue = entry.Issue;
        if (entry.Drawing is { } drawing)
            drawing.Styles.Meter = styles.Meter;
        return entry.Drawing;
    }

    private void Ask(WebReference file, Entry entry, ReferrerPolicy? policy) =>
        files.Read(
            file,
            NetworkDestination.Image,
            answer => Parse(answer),
            made =>
            {
                if (!isAlive())
                    return;
                (HtmlDocument? document, int length, string? issue) = made;
                _bytes += length;
                if (document is null || _bytes > MaxBytes)
                    entry.Issue = "A file that an SVG use element names is not shown: " + (issue ?? "it is too large.");
                else
                {
                    var own = new StyleEngine(document, styles.Media, loadSheet: null, observe: false);
                    entry.Drawing = new Drawing(document, own, new SvgTargets(own));
                }
                read();
            },
            policy,
            most: MaxBytes
        );

    private (HtmlDocument? Document, int Length, string? Issue) Parse(PageFile answer)
    {
        if ((answer.Reason ?? answer.StatusRefusal) is { } reason)
            return (null, 0, reason);
        if (answer.IsOpaque || !page.IsOwn(answer.Location))
            return (null, 0, "it is of another origin.");
        if (answer.MediaType is not ("image/svg+xml" or "text/xml" or "application/xml"))
            return (null, 0, "it is no SVG.");
        if (answer.Length > MaxBytes)
            return (null, 0, null);
        // As inline SVG is read, which has no namespace prefixes.
        var options = new HtmlParserOptions { MaxDepth = MaxDepth };
        return (HtmlDocument.Parse("<!doctype html><body>" + answer.Text(Encoding.UTF8), options), answer.Content.Length, null);
    }
}
