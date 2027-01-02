using Darkraise.Layout;
using Darkraise.Scripting;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

// Forms: what submits one, whether it may go, and where it goes. Without a network a form is not sent, which is reported.
public sealed partial class WebPage
{
    // The form whose submit event is being heard.
    private HtmlElement? _submitting;

    // A button's click, Enter in a field or requestSubmit(): the controls are checked and the page's scripts hear of it.
    private void Submit(Load page, HtmlElement form, HtmlElement? submitter, ClickSource source)
    {
        if (ReferenceEquals(_submitting, form) || form.OwnerDocument is { Inert: not null })
            return;
        HtmlElement? outer = _submitting;
        _submitting = form;
        try
        {
            if (!MaySubmit(page, form, submitter))
                return;
            if (page.Scripting is { Dom: { } dom })
            {
                JsValue by = dom.Wrap(submitter);
                if (!dom.Fire(form, EventInterface.Submit, "submit", bubbles: true, cancelable: true, ("submitter", by)))
                    return;
            }
        }
        finally
        {
            _submitting = outer;
        }
        if (IsLive(page))
            Send(page, form, submitter, source);
    }

    // As form.submit() does at once.
    private void Send(Load page, HtmlElement form, HtmlElement? submitter, ClickSource source)
    {
        if (form.OwnerDocument is { Inert: not null })
            return;
        bool isDialog = FormSubmission.IsDialog(form, submitter);
        if (isDialog && DialogAround(form) is { } dialog)
        {
            CloseDialog(page, dialog, submitter?.GetAttributeValue("value"));
            return;
        }
        HtmlSourcePosition at = (submitter ?? form).SourcePosition;
        if (_options.Network is null)
        {
            if (source.ByScript)
                page.Runtime.Add(PageIssueKind.Html, ReportClassification.FormNotSent, page.LocationOf(at));
            else
                page.Add(at, PageIssueSeverity.NotShown, PageIssueKind.Html, ReportClassification.FormNotSent);
            return;
        }
        if (isDialog || !DomBindings.IsInPage(form))
            return;
        PageIdentity identity = page.Identity;
        bool hasAddress = identity.IsWeb || identity.FilePath is not null;
        var from = new FormPage(hasAddress ? identity.Own : null, identity.ActionBase, page.Document.Encoding);
        var fields = new FormEntrySource
        {
            FieldOf = FieldOf,
            Layout = () =>
            {
                LayOut(page);
                return _layout;
            },
            Charset = PageText.NameOf(FormSubmissionEncoding.Of(form, from.Encoding)),
            ClickedAt = PointIn(submitter, source),
        };
        List<FormEntry>? entries = page.Scripting is { Dom: { } dom }
            ? dom.EntriesOf(form, submitter, fields)
            : FormSubmissionEntries.Of(form, submitter, fields);
        // The listeners of formdata may have done anything.
        if (entries is null || !IsLive(page))
            return;
        FormSubmission sent = FormSubmission.Create(
            form,
            submitter,
            entries,
            from,
            _host.FillRandom,
            _options.Limits.MaxResourceBytes
        );
        if (sent.Refusal is var (kind, message))
        {
            page.Runtime.Add(kind, message, page.LocationOf(at));
            return;
        }
        (bool opens, WebPage? window) = RouteOf(sent.Target);
        opens |= source.NewWindow;
        sent = sent with { NewWindow = opens, Window = opens ? null : window };
        if (!page.Allows.HasFlag(SandboxAllows.Forms))
        {
            RefuseToLeave(page, sent.Action, Sandboxed);
            return;
        }
        LoadGate? gate = identity.Guard?.GateNow(PolicyDirective.FormAction);
        HeldLoad? held =
            WebAddress.Parse(sent.Href, from.Base) is { } action && gate is not null ? identity.Guard?.Hold(gate, action) : null;
        if (held?.Refusal is { } refusal)
        {
            RefuseToLeave(page, sent.Action, refusal.TrimEnd('.'));
            return;
        }
        if (WebReference.ScriptOf(sent.Href) is not null || WebReference.ObjectOf(sent.Href) is not null)
            Navigate(sent.Href, new LinkTerms(null, sent.NewWindow, null, null) { Window = sent.Window });
        else if (StaysOn(page, sent))
            MoveToFragment(page, sent.Location[(sent.Location.IndexOf('#') + 1)..], isReplacing: false);
        else if (!source.ByScript)
            Leave(WayTo(page, sent, NavigationMode.Push, gate, held), isUsers: true);
        else if (!HasActivation && (sent.NewWindow || NeedsUser(sent.Kind)))
            RefuseToLeave(page, sent.Action);
        else
            LeaveLater(page, WayTo(page, sent, ModeOf(page, NavigationMode.Push), gate, held));
    }

    private static WebNavigationEventArgs WayTo(
        Load page,
        FormSubmission sent,
        NavigationMode mode,
        LoadGate? gate,
        HeldLoad? held
    )
    {
        WebNavigation? to = sent.Navigation;
        string location = sent.Location;
        if (held?.Upgraded is { } upgraded && sent.Kind == PageDestinationKind.Web && to is not null)
            to = to with { Address = location = upgraded(WebAddress.Parse(to.Address, null)!).ToString(), Upgraded = upgraded };
        return new WebNavigationEventArgs(sent.Href, location, sent.NewWindow)
        {
            Navigation = to is not null
                ? to with
                {
                    Initiator = page.Identity.Initiator,
                    Referrer = page.Identity.ReferrerTo(to.Address, sent.Referrer),
                    MayRedirectTo = held?.MayRedirectTo,
                    FormGate = gate is null || ReferenceEquals(gate, LoadGate.Open) ? null : gate,
                    ReplacesEntry = !sent.NewWindow && ReplacesEntry(page, to, mode),
                }
                : null,
            Program = sent.Kind == PageDestinationKind.Program ? sent.Action : null,
            Window = sent.Window,
        };
    }

    // Whether a form that sends nothing but its address leads to a fragment of the page as it is. A file's query is not
    // kept, so that whether it is another cannot be told.
    private static bool StaysOn(Load page, FormSubmission sent) =>
        sent is { NewWindow: false, Window: null, Navigation: { Method: "GET" } }
        && sent.Location.IndexOf('#') is >= 0 and var hash
        && page.Identity is { IsWeb: true, Own: var own }
        && own.ToString().AsSpan().SequenceEqual(sent.Location.AsSpan(0, hash));

    // Where in an image button the user clicked; a key, a label and a script click its corner.
    private (int X, int Y) PointIn(HtmlElement? submitter, ClickSource source) =>
        submitter is not null
        && source is { Pointer: { } pointer, ViaLabel: false }
        && FormControls.IsImageButton(submitter)
        && _layout is { } layout
        && DomBindings.PaddingEdge(layout, submitter) is var (x, y)
            ? ((int)(pointer.X - x), (int)(pointer.Y - y))
            : default;

    // Enter in a field clicks the form's first submit button; in a text field it also submits a form that has none and no
    // other text field.
    private void SubmitFrom(Load page, FormFieldState field)
    {
        if (DomBindings.FormOf(field.Element) is not { } form)
            return;
        if (ControlsOf(page.Document).DefaultOf(form) is { } button)
        {
            if (!IsDisabledControl(button))
                Click(page, button, new ClickSource(null));
            return;
        }
        if (
            field.IsText
            && ControlsIn(form).Count(control => control.LocalName == "input" && FieldOf(control) is { IsText: true }) <= 1
        )
            Submit(page, form, null, new ClickSource(null));
    }
}
