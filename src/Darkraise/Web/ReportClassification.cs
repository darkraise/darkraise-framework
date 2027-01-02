using System.Globalization;
using Darkraise.Css.Cascade;
using Darkraise.Layout;
using Darkraise.Text.Html.Parsing;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>
/// D4's table: the severity, badge and message of every issue the parser, the style engine, layout and the page
/// runtime find. The CSS properties that are <c>Ignored</c> are listed in <c>CssProperties.Ignored</c>, where the
/// declaration parser reads them.
/// </summary>
internal static class ReportClassification
{
    internal const string ScriptNotRun = "Scripts do not run (the host turned them off).";
    internal const string ModuleOfFile = "a page opened from a file runs only the modules written in it.";
    internal const string ImportMapOfFile =
        "An import map's file is not read: the map has to stand in the page itself, so its rules do not count.";
    internal const string FileNotOpened = "A page of a web server opens no file of this computer.";
    internal const string UnclosedNotRun = "A script without its end tag does not run: </script> is missing.";
    internal const string FormNotSent = "Form submission is not supported: the form was not sent.";
    internal const string TimerCodeNotRun = "Timer code given as a string does not run (eval is not supported).";

    // Elements the renderer leaves out (the plan's out-of-scope list): each is drawn as an empty box or not at all.
    internal static readonly IReadOnlySet<string> UnsupportedElements = new HashSet<string>(StringComparer.Ordinal)
    {
        "iframe",
        "frame",
        "frameset",
        "video",
        "audio",
        "canvas",
        "object",
        "embed",
        "portal",
        "math",
    };

    // Script types that are scripts, or say what names in scripts stand for; any other type is a data block, which never runs in a browser either.
    internal static readonly IReadOnlySet<string> ScriptTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "",
        "text/javascript",
        "application/javascript",
        "application/ecmascript",
        "application/x-ecmascript",
        "application/x-javascript",
        "text/ecmascript",
        "text/jscript",
        "text/livescript",
        "text/x-ecmascript",
        "text/x-javascript",
        "module",
        "importmap",
    };

    internal static PageIssueSeverity SeverityOf(CssIssueSeverity severity) =>
        severity == CssIssueSeverity.Ignored ? PageIssueSeverity.Ignored : PageIssueSeverity.NotShown;

    // A style issue other than a sheet that was not loaded, which the page words from what its loader answered.
    internal static (PageIssueKind Kind, string Message) Of(CssIssueKind kind, string subject) =>
        kind switch
        {
            CssIssueKind.UnknownProperty => (PageIssueKind.Css, $"Unsupported property {subject}."),
            CssIssueKind.UnsupportedValue => (PageIssueKind.Css, $"Unsupported value {subject}."),
            CssIssueKind.IgnoredProperty => (PageIssueKind.Css, $"{subject} has no effect."),
            CssIssueKind.VendorPrefixed => (PageIssueKind.Css, $"{subject} has no effect (a vendor-prefixed property)."),
            CssIssueKind.UnsupportedAtRule => (PageIssueKind.Css, $"Unsupported at-rule {subject}: its rules are left out."),
            CssIssueKind.IgnoredAtRule => (PageIssueKind.Css, $"{subject} has no effect on screen."),
            CssIssueKind.UnsupportedSelector => (PageIssueKind.Css, $"Unsupported selector {subject}: its rule is left out."),
            CssIssueKind.SheetLimit => (
                PageIssueKind.Limit,
                $"A style sheet reached its limit ({subject}): the rest is left out."
            ),
            CssIssueKind.StyleSize => (
                PageIssueKind.Limit,
                "The page's styles take more memory than they may: the elements left are not shown."
            ),
            CssIssueKind.SheetNotLoaded => (
                PageIssueKind.Css,
                $"Style sheet {subject} not loaded: an import cycle, or too deep."
            ),
            CssIssueKind.InvalidVariable => (PageIssueKind.Css, $"Variable {subject} could not be substituted."),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    internal static (PageIssueKind Kind, string Message) Of(LayoutIssueKind kind, string subject) =>
        kind switch
        {
            LayoutIssueKind.TreeDepth => (
                PageIssueKind.Limit,
                $"Elements nested deeper than {WebLimits.MaxTreeDepth} levels are not shown (first: <{subject}>)."
            ),
            LayoutIssueKind.ListStyle => (
                PageIssueKind.Css,
                $"Unsupported list-style-type {subject}: its markers count in decimal."
            ),
            LayoutIssueKind.LayoutBudget => (
                PageIssueKind.Limit,
                "Layout reached its budget: flex and grid items are laid out without measuring them first, and boxes beside floats keep the width of their first try."
            ),
            LayoutIssueKind.TableColumns => (
                PageIssueKind.Limit,
                "A table has more than 10,000 columns: the cells past them are not shown."
            ),
            LayoutIssueKind.TableSpans => (
                PageIssueKind.Limit,
                "The page's tables have too many spanned cells: the rest span one row and column."
            ),
            LayoutIssueKind.MaskElement => (
                PageIssueKind.Css,
                "An SVG mask element is not applied to an HTML element: it is shown without its mask."
            ),
            LayoutIssueKind.GradientStops => (
                PageIssueKind.Limit,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"A gradient has more than {LayoutLimits.MaxGradientStops:N0} colour stops: the rest are left out."
                )
            ),
            LayoutIssueKind.ContentSize => (
                PageIssueKind.Limit,
                "The page has more boxes and text than are laid out at once: the rest is not shown."
            ),
            LayoutIssueKind.LineSize => (
                PageIssueKind.Limit,
                "The page has more lines than are laid out at once: the rest of its text is not broken into lines."
            ),
            LayoutIssueKind.DisplaySize => (
                PageIssueKind.Limit,
                "The page draws more than one frame may hold: the rest is not drawn."
            ),
            LayoutIssueKind.WritingMode => (PageIssueKind.Css, $"Vertical writing is not applied to {subject}."),
            LayoutIssueKind.ContainerPasses => (
                PageIssueKind.Limit,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The page's containers changed size after {LayoutLimits.MaxContainerPasses} layouts: the styles of the last one stand."
                )
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    internal static IEnumerable<string> Of(HtmlParseLimits limits)
    {
        if (limits.HasFlag(HtmlParseLimits.InputLength))
            yield return "The page is longer than the parser reads: the rest is left out.";
        if (limits.HasFlag(HtmlParseLimits.Nodes))
            yield return "The page has more nodes than the parser keeps: the rest is left out.";
        if (limits.HasFlag(HtmlParseLimits.Depth))
            yield return $"Elements nested deeper than {WebLimits.MaxTreeDepth} levels were moved up by the parser.";
        if (limits.HasFlag(HtmlParseLimits.Attributes))
            yield return "An element has more attributes than the parser keeps: the rest are dropped.";
    }

    internal static string HandlerNotRun(string attribute) =>
        $"Event handler attribute {WebReference.Shown(attribute)} does not run: its event is not supported.";

    internal static string UnsupportedElement(string name) => $"Unsupported element <{name}> is not shown.";

    // A reference the page did not load, in the words of the viewer's rows.
    internal static (PageIssueKind Kind, string Message) Unloaded(
        string what,
        string reference,
        WebReference resolved,
        string? reason,
        NetworkFailure failure = NetworkFailure.None
    )
    {
        string shown = WebReference.Shown(resolved.Kind == WebReferenceKind.Web ? resolved.Location : reference);
        return resolved.Kind switch
        {
            WebReferenceKind.Network => (PageIssueKind.Network, $"Blocked {what} {shown} (network access is off)"),
            WebReferenceKind.Web => (
                failure == NetworkFailure.RefusedLocalNetwork ? PageIssueKind.LocalNetwork : PageIssueKind.Network,
                $"{Capitalized(what)} {shown} not loaded: {reason}"
            ),
            _ => (PageIssueKind.File, $"{Capitalized(what)} {shown} not loaded: {reason ?? resolved.Reason}"),
        };
    }

    private static string Capitalized(string text) => string.Concat(text[..1].ToUpperInvariant(), text.AsSpan(1));
}
