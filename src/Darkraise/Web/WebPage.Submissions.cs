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
        if (ReferenceEquals(_submitting, form))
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
        if (isDialog || DomBindings.RootOf(form) is not HtmlDocument)
            return;
        var from = new FormPage(AddressOf(page), AddressOf(page) ?? FolderOf(page), page.Document.Encoding);
        var fields = new FormEntrySource
        {
            FieldOf = FieldOf,
            Layout = () =>
            {
                LayOut(page);
                return _layout;
            },
            Charset = FormSubmissionEncoding.NameOf(FormSubmissionEncoding.Of(form, from.Encoding)),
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
        sent = sent with { NewWindow = sent.NewWindow || source.NewWindow };
        if (WebReference.ScriptOf(sent.Href) is not null || WebReference.ObjectOf(sent.Href) is not null)
            Navigate(sent.Href, sent.NewWindow);
        else if (!source.ByScript || StaysOn(page, sent))
            Follow(page, sent);
        else if (MayLeave(page, sent.Location))
        {
            if (sent.NewWindow)
            {
                _activatedAt = null;
                _opening = (page, sent.Href, sent);
            }
            else
                _leaving = (page, sent.Href, sent);
            if (!IsBusy)
                Leave();
        }
    }

    private void Follow(Load page, FormSubmission sent)
    {
        if (StaysOn(page, sent))
        {
            MoveToFragment(page, sent.Location[(sent.Location.IndexOf('#') + 1)..]);
            return;
        }
        if (!sent.NewWindow)
            _leaving = null;
        // The navigation still lacks who leads there and the referrer.
        NavigationRequested?.Invoke(
            this,
            new WebNavigationEventArgs(sent.Href, sent.Location, sent.NewWindow) { Navigation = sent.Navigation }
        );
    }

    // Whether a form that sends nothing but its address leads to a fragment of the page as it is. A file's query is not
    // kept, so that whether it is another cannot be told.
    private static bool StaysOn(Load page, FormSubmission sent) =>
        sent is { NewWindow: false, Navigation: { Method: "GET" } }
        && sent.Location.IndexOf('#') is >= 0 and var hash
        && AddressOf(page) is { Scheme: "http" or "https" } own
        && (own with { Fragment = null }).ToString().AsSpan().SequenceEqual(sent.Location.AsSpan(0, hash));

    // What the addresses of markup without a file are relative to.
    private static WebAddress? FolderOf(Load page) =>
        WebAddress.Parse(WebAddress.OfFile(Path.GetFullPath(Path.Combine(page.BaseDirectory, "page"))), null);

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
