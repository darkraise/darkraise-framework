using System.Text;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>What a form's submission takes of its page.</summary>
/// <param name="Address">The document's address, where a form without an action goes; null for markup without one.</param>
/// <param name="Base">What the form's action is resolved against; null for nothing.</param>
/// <param name="Encoding">The document's encoding.</param>
internal readonly record struct FormPage(WebAddress? Address, WebAddress? Base, Encoding Encoding)
{
    internal bool IsWeb => Address is { Scheme: "http" or "https" };

    // Of a local page.
    internal string? Folder =>
        Base is { Scheme: "file" } && WebReference.Resolve(Base.ToString(), "/") is { Kind: WebReferenceKind.Local } file
            ? Path.GetDirectoryName(file.Location)
            : null;
}

/// <summary>
/// Where a form goes and what it sends there (HTML §4.10.22.3), from its attributes and those of the button that submits it.
/// </summary>
internal sealed record FormSubmission
{
    // As in Chrome, which opens no longer address.
    internal const int MaxAddressLength = 2 * 1024 * 1024;

    // The action as the document gives it. A javascript: or blob: one is a link's to follow: the rest stays empty.
    internal required string Href { get; init; }

    // The action as the report shows it: without a query, which has what the user typed.
    internal string Action { get; init; } = "about:blank";

    internal PageDestinationKind Kind { get; init; } = PageDestinationKind.Blank;

    // As WebNavigationEventArgs.Location.
    internal string Location { get; init; } = "";

    // Null where the form leads neither to a web address nor to a local file.
    internal WebNavigation? Navigation { get; init; }

    // Whether the form's target asks for another window.
    internal bool NewWindow { get; init; }

    // The name of the window that it leads elsewhere, as the form or the page gives it, and which page of this window that is.
    internal string Target { get; init; } = "";

    internal WebPage? Window { get; init; }

    // What the form says of the referrer; null for nothing.
    internal ReferrerPolicy? Referrer { get; init; }

    // Why nothing is sent; null when it is.
    internal (PageIssueKind Kind, string Message)? Refusal { get; init; }

    internal static bool IsDialog(HtmlElement form, HtmlElement? submitter) =>
        AttributeOf(form, submitter, "method").Equals("dialog", StringComparison.OrdinalIgnoreCase);

    // The entries are the form's, in the encoding that FormSubmissionEncoding gives.
    internal static FormSubmission Create(
        HtmlElement form,
        HtmlElement? submitter,
        IReadOnlyList<FormEntry> entries,
        in FormPage page,
        Action<Span<byte>> fillRandom,
        int maxBytes
    )
    {
        string action = AttributeOf(form, submitter, "action").Trim(DomBindings.AsciiWhitespace);
        var made = new FormSubmission
        {
            Href = action,
            NewWindow = OpensWindow(TargetOf(form, submitter)),
            Target = TargetOf(form, submitter),
            Referrer = ReferrerPolicies.OfElement(form),
        };
        if (WebReference.ScriptOf(action) is not null || WebReference.ObjectOf(action) is not null)
            return made;
        if (action.Length == 0 && page.Address is null)
            return made with { Location = "about:blank" };
        WebAddress? address = action.Length == 0 ? page.Address : WebAddress.Parse(action, page.Base);
        PageDestination to = PageDestination.Of(address, page.IsWeb, page.Folder);
        if (address is null)
            return made.Refused(PageIssueKind.Html, $"{WebReference.Shown(action)} is not an address.");
        if (to.Kind == PageDestinationKind.ForeignFile)
            return made.Refused(PageIssueKind.Html, "a web page does not open a local file.");
        if (to.Reason is { } reason)
            return made.Refused(to.Kind == PageDestinationKind.BadFile ? PageIssueKind.File : PageIssueKind.Html, reason);
        // A file takes neither a query nor a body.
        if (to.Kind == PageDestinationKind.File)
            return made with
            {
                Kind = to.Kind,
                Action = to.Location,
                Location = to.Location,
                Navigation = new WebNavigation { Address = to.Address },
            };
        bool isWeb = to.Kind == PageDestinationKind.Web;
        made = made with { Kind = to.Kind, Action = address.WithQuery(null).ToString() };
        Encoding encoding = FormSubmissionEncoding.Of(form, page.Encoding);
        if (!AttributeOf(form, submitter, "method").Equals("post", StringComparison.OrdinalIgnoreCase))
        {
            var query = new FormSubmissionBody(encoding, Math.Min(maxBytes, MaxAddressLength));
            query.WriteUrlEncoded(entries);
            return query.IsTooLarge ? made.TooLarge() : made.To(address.WithQuery(TextOf(query)), isWeb);
        }
        string type = AttributeOf(form, submitter, "enctype").ToLowerInvariant();
        if (address.Scheme == "mailto")
        {
            var text = new FormSubmissionBody(encoding, Math.Min(maxBytes, MaxAddressLength));
            if (type == "text/plain")
                text.WritePlainText(entries);
            else
                text.WriteUrlEncoded(entries);
            var mail = new FormSubmissionBody(Encoding.UTF8, Math.Min(maxBytes, MaxAddressLength));
            mail.WriteEscaped(encoding.GetString(text.Bytes.Span));
            if (text.IsTooLarge || mail.IsTooLarge)
                return made.TooLarge();
            string before = address.Query is { Length: > 0 } given ? given + "&" : "";
            return made.To(
                address.WithQuery($"{before}body={TextOf(mail).Replace("+", "%20", StringComparison.Ordinal)}"),
                isWeb
            );
        }
        if (!isWeb)
            return made.To(address, isWeb);
        var body = new FormSubmissionBody(encoding, maxBytes);
        switch (type)
        {
            case "multipart/form-data":
                string boundary = FormSubmissionBody.NewBoundary(fillRandom);
                body.WriteMultipart(entries, boundary);
                type = $"{type}; boundary={boundary}";
                break;
            case "text/plain":
                body.WritePlainText(entries);
                break;
            default:
                body.WriteUrlEncoded(entries);
                type = "application/x-www-form-urlencoded";
                break;
        }
        if (body.IsTooLarge)
            return made.TooLarge();
        string location = address.ToString();
        return made with
        {
            Location = location,
            Navigation = new WebNavigation
            {
                Address = location,
                Method = "POST",
                Body = body.Bytes,
                ContentType = type,
            },
        };
    }

    // The button's own attribute comes first, also an empty one.
    private static string AttributeOf(HtmlElement form, HtmlElement? submitter, string name) =>
        submitter?.GetAttributeValue("form" + name) ?? form.GetAttributeValue(name) ?? "";

    private static string TargetOf(HtmlElement form, HtmlElement? submitter) =>
        submitter?.GetAttributeValue("formtarget")
        ?? form.GetAttributeValue("target")
        ?? DomBindings
            .Elements(DomBindings.RootOf(form))
            .FirstOrDefault(element => element.LocalName == "base" && element.HasAttribute("target"))
            ?.GetAttributeValue("target")
        ?? "";

    // Without a frame of that name it is another window's.
    private static bool OpensWindow(string target) => target.ToLowerInvariant() is not ("" or "_self" or "_parent" or "_top");

    private static string TextOf(FormSubmissionBody body)
    {
        Heap.Allocate(Heap.StringBytes(body.Bytes.Length));
        return Encoding.ASCII.GetString(body.Bytes.Span);
    }

    private FormSubmission To(WebAddress address, bool isWeb)
    {
        string location = isWeb ? address.ToString() : address.ToProgramString();
        return this with { Location = location, Navigation = isWeb ? new WebNavigation { Address = location } : null };
    }

    private FormSubmission TooLarge() => Refused(PageIssueKind.Limit, "it is larger than a page may send.");

    private FormSubmission Refused(PageIssueKind kind, string reason) =>
        this with
        {
            Refusal = (kind, RuntimeIssues.Cut($"The form was not sent: {reason}")),
        };
}
